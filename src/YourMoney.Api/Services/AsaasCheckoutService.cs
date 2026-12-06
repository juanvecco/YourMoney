#nullable enable

using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using YourMoney.Api.Configuration;
using YourMoney.Infrastructure.Data;

namespace YourMoney.Api.Services;

public sealed record CobrancaOfertaDto(decimal Valor, string Moeda, string Periodicidade, string Forma, string Descricao, DateTime PrimeiraCobranca);
public sealed record CobrancaAssinaturaDto(string Status, string SituacaoPagamento, decimal Valor, string Moeda, string Periodicidade, DateTime? ProximaCobranca, DateTime? VencimentoPagamento, string? LinkPagamento, bool PodeCancelar);
public sealed record CobrancaResumoDto(bool CobrancaDisponivel, CobrancaOfertaDto? Oferta, CobrancaAssinaturaDto? Assinatura);
public sealed record CobrancaCheckoutDto(string CheckoutUrl, string Status);

public enum ResultadoCheckout { Criado, Existente, Indisponivel, Conflito, Falha, Incerto }
public sealed record CobrancaCheckoutResultado(ResultadoCheckout Resultado, CobrancaCheckoutDto? Dados = null);
public enum ResultadoCancelamento { Solicitado, NaoEncontrado, Conflito, Falha }
public enum ResultadoWebhook { Aceito, TokenInvalido, PayloadInvalido }

public sealed class AsaasCheckoutService
{
    private const string StatusCriando = "criando_checkout";
    private const string StatusAguardando = "aguardando_pagamento";
    private const string StatusIncerto = "criacao_inconclusiva";
    private readonly ApplicationDbContext _db;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptionsMonitor<AsaasBillingOptions> _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<AsaasCheckoutService> _logger;

    public AsaasCheckoutService(
        ApplicationDbContext db,
        IHttpClientFactory httpClientFactory,
        IOptionsMonitor<AsaasBillingOptions> options,
        TimeProvider clock,
        ILogger<AsaasCheckoutService> logger)
    {
        _db = db;
        _httpClientFactory = httpClientFactory;
        _options = options;
        _clock = clock;
        _logger = logger;
    }

    public async Task<CobrancaResumoDto> ObterResumoAsync(string userId, CancellationToken cancellationToken)
    {
        var config = _options.CurrentValue;
        if (!config.IsAvailable())
            return new CobrancaResumoDto(false, null, null);

        var latest = await _db.CobrancasAssinatura
            .Where(row => row.UserId == userId)
            .OrderByDescending(row => row.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

        var ofertaDisponivel = latest?.OpenUserId is null;
        CobrancaOfertaDto? oferta = null;
        if (ofertaDisponivel)
        {
            var timezone = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
            var localNow = TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), timezone);
            var firstDue = DateTime.SpecifyKind(localNow.Date.AddDays(config.FirstChargeOffsetDays!.Value), DateTimeKind.Unspecified);
            oferta = new CobrancaOfertaDto(
                config.MonthlyValue!.Value,
                "BRL",
                "MENSAL",
                "Cartão de crédito",
                config.Description!.Trim(),
                TimeZoneInfo.ConvertTimeToUtc(firstDue, timezone));
        }

        CobrancaAssinaturaDto? assinatura = latest is null ? null : new CobrancaAssinaturaDto(
            latest.Status,
            latest.PaymentStatus,
            latest.Value,
            latest.Currency,
            latest.Cycle == "MONTHLY" ? "MENSAL" : latest.Cycle,
            latest.NextDueAtUtc,
            latest.PaymentDueAtUtc,
            SafePaymentUrl(latest.PaymentUrl),
            latest.Status == "ativa" && !string.IsNullOrWhiteSpace(latest.AsaasSubscriptionId));

        return new CobrancaResumoDto(ofertaDisponivel, oferta, assinatura);
    }

    public async Task<CobrancaCheckoutResultado> IniciarCheckoutAsync(string userId, CancellationToken cancellationToken)
    {
        var config = _options.CurrentValue;
        if (!config.IsAvailable()) return new(ResultadoCheckout.Indisponivel);

        var latest = await _db.CobrancasAssinatura
            .Where(row => row.UserId == userId)
            .OrderByDescending(row => row.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

        if (latest?.Status == StatusAguardando && !string.IsNullOrWhiteSpace(latest.AsaasCheckoutId))
            return new(ResultadoCheckout.Existente, new CobrancaCheckoutDto(config.BuildCheckoutUri(latest.AsaasCheckoutId).ToString(), latest.Status));

        if (latest?.OpenUserId is not null)
            return new(ResultadoCheckout.Conflito);

        var now = _clock.GetUtcNow().UtcDateTime;
        var timezone = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
        var localNow = TimeZoneInfo.ConvertTime(_clock.GetUtcNow(), timezone);
        var dueLocalDate = DateTime.SpecifyKind(localNow.Date.AddDays(config.FirstChargeOffsetDays!.Value), DateTimeKind.Unspecified);
        var dueDate = DateOnly.FromDateTime(dueLocalDate);
        var attempt = new CobrancaAssinatura
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            OpenUserId = userId,
            ExternalReference = Guid.NewGuid().ToString("N"),
            Status = StatusCriando,
            PaymentMethod = "CREDIT_CARD",
            Value = config.MonthlyValue!.Value,
            Currency = "BRL",
            Cycle = "MONTHLY",
            NextDueAtUtc = TimeZoneInfo.ConvertTimeToUtc(dueLocalDate, timezone),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        _db.CobrancasAssinatura.Add(attempt);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsOpenCheckoutSlotConflict(exception))
        {
            _db.Entry(attempt).State = EntityState.Detached;
            var existing = await _db.CobrancasAssinatura
                .Where(row => row.OpenUserId == userId)
                .OrderByDescending(row => row.CreatedAtUtc)
                .FirstOrDefaultAsync(cancellationToken);
            if (existing?.Status == StatusAguardando && !string.IsNullOrWhiteSpace(existing.AsaasCheckoutId))
                return new(ResultadoCheckout.Existente,
                    new CobrancaCheckoutDto(config.BuildCheckoutUri(existing.AsaasCheckoutId).ToString(), existing.Status));
            return new(ResultadoCheckout.Conflito);
        }

        var payload = new
        {
            billingTypes = new[] { "CREDIT_CARD" },
            chargeTypes = new[] { "RECURRENT" },
            minutesToExpire = config.CheckoutMinutesToExpire,
            externalReference = attempt.ExternalReference,
            callback = new
            {
                successUrl = config.CallbackUrl("confirmando"),
                cancelUrl = config.CallbackUrl("cancelado"),
                expiredUrl = config.CallbackUrl("expirado")
            },
            items = new[] { new { name = config.Description!.Trim(), description = config.Description.Trim(), quantity = 1, value = config.MonthlyValue.Value } },
            subscription = new { cycle = "MONTHLY", nextDueDate = dueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }
        };

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(config.AsaasApiBaseUrl!.TrimEnd('/') + "/"), "checkouts"));
            request.Headers.TryAddWithoutValidation("access_token", config.AsaasApiKey);
            request.Content = JsonContent.Create(payload);
            var client = _httpClientFactory.CreateClient("AsaasBilling");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                SetStatus(attempt, (int)response.StatusCode >= 500 ? StatusIncerto : "falha_confirmada");
                attempt.UpdatedAtUtc = _clock.GetUtcNow().UtcDateTime;
                await _db.SaveChangesAsync(cancellationToken);
                _logger.LogWarning("Asaas Checkout creation returned HTTP {StatusCode}.", (int)response.StatusCode);
                return new((int)response.StatusCode >= 500 ? ResultadoCheckout.Incerto : ResultadoCheckout.Falha);
            }

            using var responseJson = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            if (!responseJson.RootElement.TryGetProperty("id", out var idElement) || idElement.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(idElement.GetString()))
            {
                SetStatus(attempt, StatusIncerto);
                attempt.UpdatedAtUtc = _clock.GetUtcNow().UtcDateTime;
                await _db.SaveChangesAsync(cancellationToken);
                return new(ResultadoCheckout.Incerto);
            }

            var checkoutId = idElement.GetString()!;
            attempt.AsaasCheckoutId = checkoutId;
            SetStatus(attempt, StatusAguardando);
            attempt.UpdatedAtUtc = _clock.GetUtcNow().UtcDateTime;
            await _db.SaveChangesAsync(cancellationToken);
            await ProcessPendingWebhookEventsAsync(attempt, null, cancellationToken);
            await _db.SaveChangesAsync(cancellationToken);
            var checkoutUrl = config.BuildCheckoutUri(checkoutId).ToString();
            return new(ResultadoCheckout.Criado, new CobrancaCheckoutDto(checkoutUrl, attempt.Status));
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException or UriFormatException)
        {
            SetStatus(attempt, StatusIncerto);
            attempt.UpdatedAtUtc = _clock.GetUtcNow().UtcDateTime;
            await _db.SaveChangesAsync(cancellationToken);
            _logger.LogWarning("Asaas Checkout creation has an inconclusive result ({ExceptionType}).", exception.GetType().Name);
            return new(ResultadoCheckout.Incerto);
        }
    }

    public async Task<ResultadoCancelamento> SolicitarCancelamentoAsync(string userId, CancellationToken cancellationToken)
    {
        var config = _options.CurrentValue;
        if (!config.IsApiAvailable()) return ResultadoCancelamento.Falha;

        var subscription = await _db.CobrancasAssinatura
            .Where(row => row.UserId == userId && row.Status == "ativa")
            .OrderByDescending(row => row.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);
        if (subscription is null || string.IsNullOrWhiteSpace(subscription.AsaasSubscriptionId))
            return ResultadoCancelamento.NaoEncontrado;
        if (subscription.CancelRequestedAtUtc is not null)
            return ResultadoCancelamento.Conflito;

        try
        {
            var client = _httpClientFactory.CreateClient("AsaasBilling");
            var uri = new Uri(new Uri(config.AsaasApiBaseUrl!.TrimEnd('/') + "/"), $"subscriptions/{Uri.EscapeDataString(subscription.AsaasSubscriptionId)}");
            using var request = new HttpRequestMessage(HttpMethod.Delete, uri);
            request.Headers.TryAddWithoutValidation("access_token", config.AsaasApiKey);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Asaas subscription cancellation returned HTTP {StatusCode}.", (int)response.StatusCode);
                return ResultadoCancelamento.Falha;
            }

            subscription.CancelRequestedAtUtc = _clock.GetUtcNow().UtcDateTime;
            SetStatus(subscription, "cancelamento_pendente");
            subscription.UpdatedAtUtc = _clock.GetUtcNow().UtcDateTime;
            await _db.SaveChangesAsync(cancellationToken);
            return ResultadoCancelamento.Solicitado;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or UriFormatException)
        {
            _logger.LogWarning("Asaas subscription cancellation has an inconclusive result ({ExceptionType}).", exception.GetType().Name);
            return ResultadoCancelamento.Falha;
        }
    }

    public async Task<ResultadoWebhook> ValidarEProcessarWebhookAsync(string? presentedToken, JsonElement payload, CancellationToken cancellationToken)
    {
        var expected = _options.CurrentValue.AsaasWebhookToken;
        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(presentedToken)
            || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(presentedToken)))
            return ResultadoWebhook.TokenInvalido;

        if (!TryReadWebhook(payload, out var incoming)) return ResultadoWebhook.PayloadInvalido;

        if (await _db.AsaasWebhookEvents.AnyAsync(row => row.ProviderEventId == incoming.ProviderEventId, cancellationToken))
            return ResultadoWebhook.Aceito;

        var stored = new AsaasWebhookEvent
        {
            Id = Guid.NewGuid(),
            ProviderEventId = incoming.ProviderEventId,
            EventType = incoming.EventType,
            CheckoutId = incoming.CheckoutId,
            SubscriptionId = incoming.SubscriptionId,
            PaymentId = incoming.PaymentId,
            CustomerId = incoming.CustomerId,
            ExternalReference = incoming.ExternalReference,
            ProviderStatus = incoming.Status,
            ProviderDueDate = incoming.DueDate,
            PaymentUrl = incoming.PaymentUrl,
            ReceivedAtUtc = _clock.GetUtcNow().UtcDateTime
        };

        await using var transaction = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        _db.AsaasWebhookEvents.Add(stored);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            if (transaction is not null)
                await transaction.RollbackAsync(cancellationToken);
            _db.Entry(stored).State = EntityState.Detached;
            if (await _db.AsaasWebhookEvents.AnyAsync(row => row.ProviderEventId == incoming.ProviderEventId, cancellationToken))
                return ResultadoWebhook.Aceito;
            throw;
        }

        var subscription = await ProcessStoredEventAsync(stored, cancellationToken);
        if (subscription is not null)
            await ProcessPendingWebhookEventsAsync(subscription, stored.Id, cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);
        if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        return ResultadoWebhook.Aceito;
    }

    private async Task<CobrancaAssinatura?> ProcessStoredEventAsync(AsaasWebhookEvent webhook, CancellationToken cancellationToken)
    {
        var knownEvents = new HashSet<string>(StringComparer.Ordinal)
        {
            "CHECKOUT_CREATED", "CHECKOUT_PAID", "CHECKOUT_CANCELED", "CHECKOUT_EXPIRED",
            "SUBSCRIPTION_CREATED", "SUBSCRIPTION_UPDATED", "SUBSCRIPTION_INACTIVATED", "SUBSCRIPTION_DELETED",
            "PAYMENT_CREATED", "PAYMENT_UPDATED", "PAYMENT_AWAITING_RISK_ANALYSIS", "PAYMENT_AUTHORIZED", "PAYMENT_CONFIRMED", "PAYMENT_RECEIVED",
            "PAYMENT_OVERDUE", "PAYMENT_CREDIT_CARD_CAPTURE_REFUSED", "PAYMENT_REPROVED_BY_RISK_ANALYSIS",
            "PAYMENT_REFUNDED", "PAYMENT_PARTIALLY_REFUNDED", "PAYMENT_DELETED", "PAYMENT_RESTORED",
            "PAYMENT_CHARGEBACK_REQUESTED", "PAYMENT_CHARGEBACK_DISPUTE", "PAYMENT_AWAITING_CHARGEBACK_REVERSAL"
        };
        if (!knownEvents.Contains(webhook.EventType))
        {
            webhook.ProcessedAtUtc = _clock.GetUtcNow().UtcDateTime;
            return null;
        }

        CobrancaAssinatura? subscription = null;
        if (!string.IsNullOrWhiteSpace(webhook.ExternalReference))
            subscription = await _db.CobrancasAssinatura.FirstOrDefaultAsync(row => row.ExternalReference == webhook.ExternalReference, cancellationToken);
        subscription ??= !string.IsNullOrWhiteSpace(webhook.CheckoutId)
            ? await _db.CobrancasAssinatura.FirstOrDefaultAsync(row => row.AsaasCheckoutId == webhook.CheckoutId, cancellationToken)
            : null;
        subscription ??= !string.IsNullOrWhiteSpace(webhook.SubscriptionId)
            ? await _db.CobrancasAssinatura.FirstOrDefaultAsync(row => row.AsaasSubscriptionId == webhook.SubscriptionId, cancellationToken)
            : null;
        subscription ??= !string.IsNullOrWhiteSpace(webhook.CustomerId)
            ? await _db.CobrancasAssinatura
                .Where(row => row.AsaasCustomerId == webhook.CustomerId)
                .OrderByDescending(row => row.CreatedAtUtc)
                .FirstOrDefaultAsync(cancellationToken)
            : null;

        if (subscription is null) return null; // evento pode chegar antes do evento que permite vinculá-lo

        if (!string.IsNullOrWhiteSpace(webhook.CheckoutId)) subscription.AsaasCheckoutId = webhook.CheckoutId;
        if (!string.IsNullOrWhiteSpace(webhook.CustomerId)) subscription.AsaasCustomerId = webhook.CustomerId;
        if (!string.IsNullOrWhiteSpace(webhook.SubscriptionId)) subscription.AsaasSubscriptionId = webhook.SubscriptionId;
        if (webhook.EventType.StartsWith("PAYMENT_", StringComparison.Ordinal))
        {
            ApplyPaymentEvent(subscription, webhook);
            return subscription;
        }

        if (webhook.EventType.StartsWith("CHECKOUT_", StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(subscription.AsaasSubscriptionId))
        {
            webhook.ProcessedAtUtc = _clock.GetUtcNow().UtcDateTime;
            return subscription;
        }

        switch (webhook.EventType)
        {
            case "CHECKOUT_CREATED":
                SetStatus(subscription, StatusAguardando);
                break;
            case "CHECKOUT_PAID":
                SetStatus(subscription, "aguardando_assinatura");
                break;
            case "CHECKOUT_CANCELED":
                SetStatus(subscription, "checkout_cancelado");
                break;
            case "CHECKOUT_EXPIRED":
                SetStatus(subscription, "checkout_expirado");
                break;
            case "SUBSCRIPTION_CREATED":
            case "SUBSCRIPTION_UPDATED":
                var nextStatus = MapSubscriptionStatus(webhook.ProviderStatus);
                var alreadyTerminal = subscription.Status is "cancelada" or "expirada";
                if (!alreadyTerminal || nextStatus is "cancelada" or "expirada")
                    SetStatus(subscription, subscription.CancelRequestedAtUtc is not null && nextStatus == "ativa"
                        ? "cancelamento_pendente"
                        : nextStatus);
                break;
            case "SUBSCRIPTION_INACTIVATED":
            case "SUBSCRIPTION_DELETED":
                SetStatus(subscription, "cancelada");
                break;
        }

        if (TryParseProviderDateOnly(webhook.ProviderDueDate, out var dueDate))
        {
            var timezone = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
            var dueLocalDate = DateTime.SpecifyKind(dueDate.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
            subscription.NextDueAtUtc = TimeZoneInfo.ConvertTimeToUtc(dueLocalDate, timezone);
        }
        subscription.UpdatedAtUtc = _clock.GetUtcNow().UtcDateTime;
        webhook.ProcessedAtUtc = _clock.GetUtcNow().UtcDateTime;
        return subscription;
    }

    private async Task ProcessPendingWebhookEventsAsync(CobrancaAssinatura subscription, Guid? exceptEventId, CancellationToken cancellationToken)
    {
        var pending = await _db.AsaasWebhookEvents
            .Where(row => row.ProcessedAtUtc == null
                && (exceptEventId == null || row.Id != exceptEventId)
                && (row.ExternalReference == subscription.ExternalReference
                    || (subscription.AsaasCheckoutId != null && row.CheckoutId == subscription.AsaasCheckoutId)
                    || (subscription.AsaasSubscriptionId != null && row.SubscriptionId == subscription.AsaasSubscriptionId)
                    || (subscription.AsaasCustomerId != null && row.CustomerId == subscription.AsaasCustomerId)))
            .OrderBy(row => row.ReceivedAtUtc)
            .ToListAsync(cancellationToken);

        foreach (var webhook in pending)
            await ProcessStoredEventAsync(webhook, cancellationToken);
    }

    private void ApplyPaymentEvent(CobrancaAssinatura subscription, AsaasWebhookEvent webhook)
    {
        var samePayment = subscription.AsaasPaymentId is null
            || string.Equals(subscription.AsaasPaymentId, webhook.PaymentId, StringComparison.Ordinal);
        if (subscription.PaymentDueAtUtc is not null
            && TryParseProviderDateOnly(webhook.ProviderDueDate, out var incomingDueDate)
            && incomingDueDate.ToDateTime(TimeOnly.MinValue) < subscription.PaymentDueAtUtc.Value.Date
            && !string.Equals(subscription.AsaasPaymentId, webhook.PaymentId, StringComparison.Ordinal))
        {
            webhook.ProcessedAtUtc = _clock.GetUtcNow().UtcDateTime;
            return;
        }

        var staleNonFinalPaymentEvent = webhook.EventType is
            ("PAYMENT_CREATED" or "PAYMENT_UPDATED" or "PAYMENT_AWAITING_RISK_ANALYSIS" or "PAYMENT_AUTHORIZED"
                or "PAYMENT_OVERDUE" or "PAYMENT_CREDIT_CARD_CAPTURE_REFUSED" or "PAYMENT_REPROVED_BY_RISK_ANALYSIS"
                or "PAYMENT_DELETED" or "PAYMENT_RESTORED");
        if (samePayment && subscription.PaymentStatus == "pago" && staleNonFinalPaymentEvent)
        {
            webhook.ProcessedAtUtc = _clock.GetUtcNow().UtcDateTime;
            return;
        }

        if (samePayment && subscription.PaymentStatus is ("estornado" or "estorno_parcial")
            && webhook.EventType is not ("PAYMENT_REFUNDED" or "PAYMENT_PARTIALLY_REFUNDED"))
        {
            webhook.ProcessedAtUtc = _clock.GetUtcNow().UtcDateTime;
            return;
        }

        subscription.PaymentStatus = webhook.EventType switch
        {
            "PAYMENT_CREATED" => "aguardando_pagamento",
            "PAYMENT_AWAITING_RISK_ANALYSIS" or "PAYMENT_AUTHORIZED" => "em_analise",
            "PAYMENT_CONFIRMED" or "PAYMENT_RECEIVED" => "pago",
            "PAYMENT_OVERDUE" => "em_atraso",
            "PAYMENT_CREDIT_CARD_CAPTURE_REFUSED" or "PAYMENT_REPROVED_BY_RISK_ANALYSIS" => "recusado",
            "PAYMENT_REFUNDED" => "estornado",
            "PAYMENT_PARTIALLY_REFUNDED" => "estorno_parcial",
            "PAYMENT_CHARGEBACK_REQUESTED" or "PAYMENT_CHARGEBACK_DISPUTE" or "PAYMENT_AWAITING_CHARGEBACK_REVERSAL" => "em_contestacao",
            "PAYMENT_DELETED" => "removido",
            "PAYMENT_RESTORED" => "aguardando_pagamento",
            _ => subscription.PaymentStatus
        };

        if (!string.IsNullOrWhiteSpace(webhook.PaymentId)) subscription.AsaasPaymentId = webhook.PaymentId;

        if (TryParseProviderDateOnly(webhook.ProviderDueDate, out var dueDate))
        {
            var timezone = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
            var dueLocalDate = DateTime.SpecifyKind(dueDate.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
            subscription.PaymentDueAtUtc = TimeZoneInfo.ConvertTimeToUtc(dueLocalDate, timezone);
        }

        subscription.PaymentUrl = SafePaymentUrl(webhook.PaymentUrl);
        if (subscription.PaymentStatus is "pago" or "estornado" or "estorno_parcial")
            subscription.PaymentUrl = null;
        subscription.UpdatedAtUtc = _clock.GetUtcNow().UtcDateTime;
        webhook.ProcessedAtUtc = _clock.GetUtcNow().UtcDateTime;
    }

    private static string MapSubscriptionStatus(string? providerStatus) => providerStatus?.ToUpperInvariant() switch
    {
        "ACTIVE" => "ativa",
        "INACTIVE" => "cancelada",
        "EXPIRED" => "expirada",
        _ => "aguardando_confirmacao"
    };

    private static void SetStatus(CobrancaAssinatura subscription, string status)
    {
        subscription.Status = status;
        subscription.OpenUserId = status is StatusCriando or StatusAguardando or StatusIncerto
            or "aguardando_assinatura" or "aguardando_confirmacao" or "ativa" or "cancelamento_pendente"
            ? subscription.UserId
            : null;
    }

    private static bool IsOpenCheckoutSlotConflict(DbUpdateException exception)
    {
        return exception.InnerException switch
        {
            SqlException sqlException when sqlException.Number is 2601 or 2627 =>
                sqlException.Message.Contains("IX_CobrancasAssinatura_OpenUserId", StringComparison.OrdinalIgnoreCase),
            PostgresException postgresException when postgresException.SqlState == PostgresErrorCodes.UniqueViolation =>
                postgresException.ConstraintName == "IX_CobrancasAssinatura_OpenUserId",
            _ => false
        };
    }

    private static bool TryParseProviderDateOnly(string? value, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var datePart = value.Length >= 10 ? value[..10] : value;
        return DateOnly.TryParseExact(datePart, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    private static bool TryReadWebhook(JsonElement payload, out IncomingAsaasEvent incoming)
    {
        incoming = default!;
        if (payload.ValueKind != JsonValueKind.Object
            || !TryReadString(payload, "id", out var eventId)
            || !TryReadString(payload, "event", out var eventType)) return false;

        var checkout = payload.TryGetProperty("checkout", out var checkoutElement) && checkoutElement.ValueKind == JsonValueKind.Object ? checkoutElement : default;
        var subscription = payload.TryGetProperty("subscription", out var subscriptionElement) && subscriptionElement.ValueKind == JsonValueKind.Object ? subscriptionElement : default;
        var payment = payload.TryGetProperty("payment", out var paymentElement) && paymentElement.ValueKind == JsonValueKind.Object ? paymentElement : default;
        var checkoutId = TryReadString(checkout, "id", out var checkoutValue) ? checkoutValue : null;
        var subscriptionId = TryReadString(subscription, "id", out var subscriptionValue) ? subscriptionValue
            : TryReadString(payment, "subscription", out var paymentSubscription) ? paymentSubscription : null;
        var paymentId = TryReadString(payment, "id", out var paymentValue) ? paymentValue : null;
        var customerId = TryReadString(subscription, "customer", out var subscriptionCustomer) ? subscriptionCustomer
            : TryReadString(checkout, "customer", out var checkoutCustomer) ? checkoutCustomer
            : TryReadString(payment, "customer", out var paymentCustomer) ? paymentCustomer : null;
        var externalReference = TryReadString(subscription, "externalReference", out var subscriptionReference) ? subscriptionReference
            : TryReadString(checkout, "externalReference", out var checkoutReference) ? checkoutReference
            : TryReadString(payment, "externalReference", out var paymentReference) ? paymentReference : null;
        var status = TryReadString(subscription, "status", out var subscriptionStatus) ? subscriptionStatus
            : TryReadString(checkout, "status", out var checkoutStatus) ? checkoutStatus
            : TryReadString(payment, "status", out var paymentStatus) ? paymentStatus : null;
        var dueDate = TryReadString(subscription, "nextDueDate", out var nextDueDate) ? nextDueDate
            : TryReadString(payment, "dueDate", out var paymentDueDate) ? paymentDueDate : null;
        var paymentUrl = TryReadString(payment, "invoiceUrl", out var invoiceUrl) ? invoiceUrl : null;
        incoming = new IncomingAsaasEvent(eventId, eventType, checkoutId, subscriptionId, paymentId, customerId, externalReference, status, dueDate, paymentUrl);
        return true;
    }

    private static bool TryReadString(JsonElement element, string property, out string value)
    {
        value = string.Empty;
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(property, out var token)
            && token.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(value = token.GetString()!);
    }

    private static string? SafePaymentUrl(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || (uri.Host != "asaas.com" && uri.Host != "www.asaas.com" && uri.Host != "sandbox.asaas.com")
            || !string.IsNullOrEmpty(uri.UserInfo))
            return null;
        return uri.ToString();
    }

    private sealed record IncomingAsaasEvent(string ProviderEventId, string EventType, string? CheckoutId, string? SubscriptionId, string? PaymentId, string? CustomerId, string? ExternalReference, string? Status, string? DueDate, string? PaymentUrl);
}
