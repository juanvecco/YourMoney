using System.Globalization;
using System.Data;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using YourMoney.Application.DTOs;
using YourMoney.Application.Interfaces;
using YourMoney.Domain.Entities;
using YourMoney.Domain.Enums;
using YourMoney.Infrastructure.Persistence;

namespace YourMoney.Api.Services;

public sealed class PluggyConfigurationException : Exception
{
    public PluggyConfigurationException(string? message = null)
        : base(message ?? "A integração com a Pluggy ainda não foi configurada.")
    {
    }
}

public sealed class PluggyCredentialsInvalidException : Exception
{
    public PluggyCredentialsInvalidException()
        : base("A Pluggy não aceitou essas credenciais. Confira o Client ID e o Client Secret no Dashboard.")
    {
    }
}

public sealed class PluggyCredentialsManagedExternallyException : Exception
{
    public PluggyCredentialsManagedExternallyException()
        : base("As credenciais Pluggy são gerenciadas pela configuração do servidor.")
    {
    }
}

public sealed class PluggyIntegrationException : Exception
{
    public PluggyIntegrationException(string message) : base(message)
    {
    }
}

public sealed class PluggyAuthorizationException : Exception
{
    public PluggyAuthorizationException()
        : base("Esta conta não é o titular configurado para a integração pessoal do Meu Pluggy.")
    {
    }
}

public sealed class PluggyConnectionLimitException : Exception
{
    public PluggyConnectionLimitException()
        : base("O limite gratuito do Meu Pluggy é de cinco conexões ativas.")
    {
    }
}

public sealed class PluggyConsentExpiredException : Exception
{
    public PluggyConsentExpiredException()
        : base("A autorização do Meu Pluggy expirou. Autorize novamente para consultar os dados.")
    {
    }
}

public sealed class PluggyTransactionAlreadyRegisteredException : Exception
{
    public PluggyTransactionImportResultDTO ExistingImport { get; }

    public PluggyTransactionAlreadyRegisteredException(PluggyTransactionImport import)
        : base("Esta transação já foi cadastrada no YourMoney.")
    {
        ExistingImport = new PluggyTransactionImportResultDTO
        {
            TransactionId = import.TransactionId,
            RecordType = import.RecordType,
            RecordId = import.RecordId,
            RegisteredAt = import.RegisteredAt
        };
    }
}

public sealed class PluggyTransactionNotImportableException : Exception
{
    public PluggyTransactionNotImportableException(string message) : base(message)
    {
    }
}

public sealed class PluggyExpenseReconciliationConflictException : Exception
{
    public string Code { get; }

    public PluggyExpenseReconciliationConflictException(string code, string message)
        : base(message)
    {
        Code = code;
    }
}

public sealed class PluggyInvestmentReconciliationConflictException : Exception
{
    public string Code { get; }

    public PluggyInvestmentReconciliationConflictException(string code, string message)
        : base(message)
    {
        Code = code;
    }
}

public sealed class PluggyInvestmentAssetConflictException : Exception
{
    public string Code { get; }

    public PluggyInvestmentAssetConflictException(string code, string message) : base(message)
    {
        Code = code;
    }
}

public readonly record struct PluggyInvestmentAssetRefreshDecision(
    bool ShouldSynchronize,
    DateTimeOffset? NextRefreshAt,
    DateTimeOffset? RetryAfterAt);

public static class PluggyInvestmentAssetRefreshPolicy
{
    public static PluggyInvestmentAssetRefreshDecision Evaluate(
        string? syncStatus,
        DateTimeOffset? lastAttemptAt,
        DateTimeOffset? lastSuccessAt,
        DateTimeOffset now,
        bool retryFailed,
        TimeSpan successfulRefreshInterval,
        TimeSpan failedRetryInterval)
    {
        var nextRefreshAt = lastSuccessAt?.Add(successfulRefreshInterval);
        var failedAttempt = string.Equals(syncStatus, "stale", StringComparison.OrdinalIgnoreCase)
            || string.Equals(syncStatus, "loading", StringComparison.OrdinalIgnoreCase);
        DateTimeOffset? retryAfterAt = failedAttempt && lastAttemptAt.HasValue
            ? lastAttemptAt.Value.Add(failedRetryInterval)
            : null;

        if (failedAttempt)
        {
            if (retryFailed)
                return new PluggyInvestmentAssetRefreshDecision(
                    !retryAfterAt.HasValue || now >= retryAfterAt.Value,
                    nextRefreshAt,
                    retryAfterAt);

            var automaticRetryAt = lastAttemptAt?.Add(successfulRefreshInterval);
            return new PluggyInvestmentAssetRefreshDecision(
                !automaticRetryAt.HasValue || now >= automaticRetryAt.Value,
                nextRefreshAt,
                retryAfterAt);
        }

        return new PluggyInvestmentAssetRefreshDecision(
            !nextRefreshAt.HasValue || now >= nextRefreshAt.Value,
            nextRefreshAt,
            null);
    }
}

public sealed class PluggyService : IPluggyService
{
    private const string ApiKeyCacheKey = "pluggy-api-key";
    private const int MeuPluggyConnectorId = 200;
    private const int MeuPluggyConnectionLimit = 5;
    private static readonly TimeSpan ApiKeyCacheDuration = TimeSpan.FromMinutes(110);
    private static readonly TimeSpan InvestmentAssetsRefreshInterval = TimeSpan.FromHours(24);
    private static readonly TimeSpan InvestmentAssetsRetryInterval = TimeSpan.FromMinutes(1);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, SemaphoreSlim> InvestmentAssetLocks = new();
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;
    private readonly IMemoryCache _cache;
    private readonly ILogger<PluggyService> _logger;
    private readonly AppDbContext _dbContext;
    private readonly IDataProtector _credentialProtector;
    private readonly IDataProtectionProvider _dataProtectionProvider;
    private readonly YourMoney.Domain.Repositories.ICarteiraRepository _carteiraRepository;
    private readonly IDespesaService _despesaService;
    private readonly IReceitaService _receitaService;
    private readonly IInvestimentoService _investimentoService;
    private readonly ICategoriaService _categoriaService;
    private static readonly SemaphoreSlim AuthenticationLock = new(1, 1);

    public PluggyService(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        IMemoryCache cache,
        ILogger<PluggyService> logger,
        AppDbContext dbContext,
        IDataProtectionProvider dataProtectionProvider,
        YourMoney.Domain.Repositories.ICarteiraRepository carteiraRepository,
        IDespesaService despesaService,
        IReceitaService receitaService,
        IInvestimentoService investimentoService,
        ICategoriaService categoriaService)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
        _cache = cache;
        _logger = logger;
        _dbContext = dbContext;
        _credentialProtector = dataProtectionProvider.CreateProtector("YourMoney.Pluggy.ClientSecret.v1");
        _dataProtectionProvider = dataProtectionProvider;
        _carteiraRepository = carteiraRepository;
        _despesaService = despesaService;
        _receitaService = receitaService;
        _investimentoService = investimentoService;
        _categoriaService = categoriaService;
    }

    public async Task<PluggyCredentialStatusDTO> ObterConfiguracaoCredenciaisAsync(
        string usuarioId,
        CancellationToken cancellationToken = default,
        Guid? carteiraId = null)
    {
        var walletId = await ObterCarteiraIdAsync(usuarioId, carteiraId, cancellationToken);
        var environmentCredentials = ObterCredenciaisDoServidor();
        var stored = await _dbContext.PluggyCredentials
            .AsNoTracking()
            .SingleOrDefaultAsync(credential => credential.UsuarioId == usuarioId && credential.CarteiraId == walletId, cancellationToken);
        if (stored is not null)
        {
            try
            {
                _ = DesprotegerSegredo(stored, walletId);
            }
            catch (System.Security.Cryptography.CryptographicException exception)
            {
                _logger.LogWarning(exception, "As credenciais Pluggy armazenadas não podem ser abertas pelo chaveiro de proteção atual.");
                return new PluggyCredentialStatusDTO
                {
                    Configured = false,
                    Source = "database",
                    ClientIdHint = CriarDicaClientId(stored.ClientId),
                    UpdatedAt = stored.UpdatedAt,
                    CanSave = true,
                    Message = MensagemCredenciaisProtegidasIndisponiveis
                };
            }

            return new PluggyCredentialStatusDTO
            {
                Configured = true,
                Source = "database",
                ClientIdHint = CriarDicaClientId(stored.ClientId),
                UpdatedAt = stored.UpdatedAt,
                CanSave = true
            };
        }

        var isPrincipalWallet = await _dbContext.Carteiras
            .AsNoTracking()
            .AnyAsync(wallet => wallet.Id == walletId && wallet.UsuarioId == usuarioId && wallet.Principal, cancellationToken);
        if (environmentCredentials.HasAnyValue
            && isPrincipalWallet
            && string.Equals(
                LerConfiguracao("PLUGGY_PERSONAL_OWNER_USER_ID", "Pluggy:PersonalOwnerUserId")?.Trim(),
                usuarioId,
                StringComparison.Ordinal))
        {
            return new PluggyCredentialStatusDTO
            {
                Configured = environmentCredentials.IsComplete,
                Source = "server",
                ClientIdHint = CriarDicaClientId(environmentCredentials.ClientId),
                CanSave = true
            };
        }

        return new PluggyCredentialStatusDTO
        {
            Configured = stored is not null,
            Source = stored is null ? "none" : "database",
            ClientIdHint = CriarDicaClientId(stored?.ClientId),
            UpdatedAt = stored?.UpdatedAt,
            CanSave = true
        };
    }

    public async Task<PluggyCredentialStatusDTO> SalvarConfiguracaoCredenciaisAsync(
        string usuarioId,
        PluggyCredentialRequestDTO request,
        CancellationToken cancellationToken = default,
        Guid? carteiraId = null)
    {
        var walletId = await ObterCarteiraIdAsync(usuarioId, carteiraId, cancellationToken);
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ClientId) || request.ClientId.Length > 200)
            throw new ArgumentException("Informe um Client ID válido.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.ClientSecret) || request.ClientSecret.Length > 1000)
            throw new ArgumentException("Informe um Client Secret válido.", nameof(request));

        var clientId = request.ClientId.Trim();
        var apiKey = await ValidarCredenciaisInformadasAsync(clientId, request.ClientSecret, cancellationToken);
        var protectedSecret = ProtegerSegredo(request.ClientSecret, walletId);
        var credential = await _dbContext.PluggyCredentials
            .SingleOrDefaultAsync(entry => entry.UsuarioId == usuarioId && entry.CarteiraId == walletId, cancellationToken);
        if (credential is null)
        {
            credential = new PluggyCredential(usuarioId, clientId, protectedSecret);
            credential.AssociarCarteira(walletId);
            _dbContext.PluggyCredentials.Add(credential);
        }
        else
        {
            credential.Atualizar(clientId, protectedSecret);
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        _cache.Set(CriarChaveCacheApi(walletId, clientId), apiKey, ApiKeyCacheDuration);
        return new PluggyCredentialStatusDTO
        {
            Configured = true,
            Source = "database",
            ClientIdHint = CriarDicaClientId(clientId),
            UpdatedAt = credential.UpdatedAt,
            CanSave = true
        };
    }

    public async Task<PluggyConnectTokenResponseDTO> CriarConnectTokenAsync(
        string clientUserId,
        Guid? connectionId,
        CancellationToken cancellationToken = default,
        Guid? carteiraId = null)
    {
        if (string.IsNullOrWhiteSpace(clientUserId))
            throw new ArgumentException("Usuário autenticado não identificado.", nameof(clientUserId));

        var walletId = await ObterCarteiraIdAsync(clientUserId, carteiraId, cancellationToken);

        PluggyConnection? connectionToReplace = null;
        if (connectionId.HasValue)
        {
            connectionToReplace = await _dbContext.PluggyConnections
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    entry => entry.Id == connectionId.Value && entry.UsuarioId == clientUserId && entry.CarteiraId == walletId,
                    cancellationToken);
            if (connectionToReplace is null)
                throw new KeyNotFoundException("Conexão bancária não encontrada.");
        }
        else if (await _dbContext.PluggyConnections.CountAsync(
                     entry => entry.UsuarioId == clientUserId && entry.CarteiraId == walletId,
                     cancellationToken) >= MeuPluggyConnectionLimit)
        {
            throw new PluggyConnectionLimitException();
        }

        var apiKey = await ObterApiKeyAsync(clientUserId, walletId, cancellationToken);
        var requestBody = CriarConnectTokenPayload(walletId.ToString("D"));
        using var response = await EnviarAsync(HttpMethod.Post, "connect_token", apiKey, requestBody, cancellationToken);
        GarantirSucesso(response, "Não foi possível iniciar a conexão bancária agora. Tente novamente.");

        var body = await response.Content.ReadFromJsonAsync<ConnectTokenResponse>(cancellationToken: cancellationToken);
        if (string.IsNullOrWhiteSpace(body?.AccessToken))
            throw new PluggyIntegrationException("A Pluggy retornou um token inválido.");

        return new PluggyConnectTokenResponseDTO
        {
            AccessToken = body.AccessToken,
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(30),
            ConnectionId = connectionToReplace?.Id
        };
    }

    public async Task<PluggyConnectionDTO> RegistrarConexaoAsync(
        string usuarioId,
        string itemId,
        CancellationToken cancellationToken = default,
        Guid? carteiraId = null)
        => await RegistrarConexaoAsync(usuarioId, itemId, null, cancellationToken, carteiraId);

    public async Task<PluggyConnectionDTO> RegistrarConexaoAsync(
        string usuarioId,
        string itemId,
        Guid? connectionId,
        CancellationToken cancellationToken = default,
        Guid? carteiraId = null)
    {
        var walletId = await ObterCarteiraIdAsync(usuarioId, carteiraId, cancellationToken);

        if (!Guid.TryParse(itemId, out var parsedItemId))
            throw new ArgumentException("A Pluggy retornou um identificador de conexão inválido.", nameof(itemId));

        var apiKey = await ObterApiKeyAsync(usuarioId, walletId, cancellationToken);
        var item = await ObterItemAsync(apiKey, parsedItemId, cancellationToken);
        var isLegacyPrincipalItem = await _dbContext.Carteiras.AnyAsync(wallet =>
            wallet.Id == walletId && wallet.UsuarioId == usuarioId && wallet.Principal, cancellationToken)
            && string.Equals(item.ClientUserId, usuarioId, StringComparison.Ordinal);
        if (!string.Equals(item.ClientUserId, walletId.ToString("D"), StringComparison.OrdinalIgnoreCase) && !isLegacyPrincipalItem)
            throw new KeyNotFoundException("Conexão bancária não encontrada para este usuário.");
        if (item.Connector?.Id != MeuPluggyConnectorId || item.IsSandbox)
            throw new ArgumentException("Somente conexões reais do conector pessoal Meu Pluggy são aceitas.", nameof(itemId));

        var institutionName = item.Connector?.Name;
        if (string.IsNullOrWhiteSpace(institutionName))
            institutionName = "Meu Pluggy";

        // Serialize the count and insert so concurrent authorizations cannot exceed five items.
        await using var connectionScope = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var connectionForItem = await _dbContext.PluggyConnections
            .SingleOrDefaultAsync(entry => entry.PluggyItemId == item.Id, cancellationToken);
        if (connectionForItem is not null
            && (!string.Equals(connectionForItem.UsuarioId, usuarioId, StringComparison.Ordinal)
                || connectionForItem.CarteiraId != walletId))
            throw new KeyNotFoundException("Esta conexão já está associada a outra carteira ou outro usuário.");

        PluggyConnection connection;
        if (connectionId.HasValue)
        {
            connection = await _dbContext.PluggyConnections
                .SingleOrDefaultAsync(
                    entry => entry.Id == connectionId.Value && entry.UsuarioId == usuarioId && entry.CarteiraId == walletId,
                    cancellationToken)
                ?? throw new KeyNotFoundException("Conexão bancária não encontrada para este usuário.");

            if (connectionForItem is not null && connectionForItem.Id != connection.Id)
                _dbContext.PluggyConnections.Remove(connectionForItem);

            connection.Atualizar(
                item.Id,
                institutionName,
                item.Connector.Id,
                item.Status,
                item.IsSandbox,
                item.LastUpdatedAt,
                item.ConsentExpiresAt);
        }
        else if (connectionForItem is not null)
        {
            connection = connectionForItem;
            connection.Atualizar(
                item.Id,
                institutionName,
                item.Connector.Id,
                item.Status,
                item.IsSandbox,
                item.LastUpdatedAt,
                item.ConsentExpiresAt);
        }
        else
        {
            var count = await _dbContext.PluggyConnections
                .CountAsync(entry => entry.UsuarioId == usuarioId && entry.CarteiraId == walletId, cancellationToken);
            if (count >= MeuPluggyConnectionLimit)
                throw new PluggyConnectionLimitException();

            connection = new PluggyConnection(
                usuarioId,
                item.Id,
                institutionName,
                item.Connector.Id,
                item.Status,
                item.IsSandbox,
                item.LastUpdatedAt,
                item.ConsentExpiresAt);
            connection.AssociarCarteira(walletId);
            _dbContext.PluggyConnections.Add(connection);
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        await connectionScope.CommitAsync(cancellationToken);
        return MapearConexao(connection);
    }

    public Task<bool> PossuiConexoesAsync(string usuarioId, CancellationToken cancellationToken = default) =>
        _dbContext.PluggyConnections.AsNoTracking()
            .AnyAsync(connection => connection.UsuarioId == usuarioId, cancellationToken);

    public async Task<IReadOnlyList<PluggyConnectionDTO>> ListarConexoesAsync(
        string usuarioId,
        CancellationToken cancellationToken = default,
        Guid? carteiraId = null)
    {
        var walletId = await ObterCarteiraIdAsync(usuarioId, carteiraId, cancellationToken);
        var connections = await AtualizarMetadadosConexoesAsync(usuarioId, walletId, cancellationToken);

        return connections.Select(MapearConexao).ToArray();
    }

    public async Task<IReadOnlyList<PluggyAccountDTO>> ListarContasAsync(
        string usuarioId,
        CancellationToken cancellationToken = default,
        Guid? carteiraId = null)
    {
        var walletId = await ObterCarteiraIdAsync(usuarioId, carteiraId, cancellationToken);
        var connections = await AtualizarMetadadosConexoesAsync(usuarioId, walletId, cancellationToken);
        if (connections.Count == 0)
            return Array.Empty<PluggyAccountDTO>();

        GarantirAutorizacoesAtivas(connections);

        var apiKey = await ObterApiKeyAsync(usuarioId, walletId, cancellationToken);
        var accounts = new List<PluggyAccountDTO>();
        foreach (var connection in connections)
        {
            var page = await ObterAsync<PluggyPage<PluggyAccount>>(
                $"accounts?itemId={Uri.EscapeDataString(connection.PluggyItemId)}",
                apiKey,
                "Não foi possível carregar as contas da instituição.",
                cancellationToken);

            foreach (var account in page.Results ?? [])
            {
                accounts.Add(new PluggyAccountDTO
                {
                    ConnectionId = connection.Id,
                    InstitutionName = connection.InstitutionName,
                    AccountId = account.Id,
                    Name = string.IsNullOrWhiteSpace(account.MarketingName) ? account.Name : account.MarketingName,
                    OriginalName = account.Name,
                    Type = account.Type,
                    Number = MascararNumeroConta(account.Number),
                    Balance = account.Balance,
                    CurrencyCode = string.IsNullOrWhiteSpace(account.CurrencyCode) ? "BRL" : account.CurrencyCode,
                    LastUpdatedAt = connection.LastUpdatedAt
                });
            }
        }

        var accountIds = accounts.Select(account => account.AccountId).ToHashSet();
        var links = await _dbContext.PluggyAccountLinks.AsNoTracking()
            .Where(link => link.UsuarioId == usuarioId && accountIds.Contains(link.AccountId))
            .Join(_dbContext.ContaFinanceira.AsNoTracking()
                    .Where(account => account.UsuarioId == usuarioId && account.CarteiraId == walletId),
                link => link.ContaFinanceiraId,
                account => account.Id,
                (link, _) => link)
            .ToListAsync(cancellationToken);
        foreach (var account in accounts)
            account.LinkedContaFinanceiraId = links.FirstOrDefault(link =>
                link.ConnectionId == account.ConnectionId && link.AccountId == account.AccountId)?.ContaFinanceiraId;

        return accounts;
    }

    public async Task<PluggyAccountDTO> VincularContaAsync(
        string usuarioId,
        PluggyAccountLinkRequestDTO request,
        CancellationToken cancellationToken = default,
        Guid? carteiraId = null)
    {
        if (request is null || request.ConnectionId == Guid.Empty || string.IsNullOrWhiteSpace(request.AccountId)
            || request.AccountId.Length > 128 || request.ContaFinanceiraId == Guid.Empty)
            throw new ArgumentException("Informe uma conta da Pluggy e uma conta manual válida.");

        var walletId = await ObterCarteiraIdAsync(usuarioId, carteiraId, cancellationToken);
        var accounts = await ListarContasAsync(usuarioId, cancellationToken, walletId);
        var source = accounts.SingleOrDefault(account => account.ConnectionId == request.ConnectionId
            && account.AccountId == request.AccountId);
        if (source is null)
            throw new KeyNotFoundException("Conta da Pluggy não encontrada nesta carteira.");

        if (request.ContaFinanceiraId.HasValue && !await _dbContext.ContaFinanceira.AnyAsync(account =>
                account.Id == request.ContaFinanceiraId.Value && account.UsuarioId == usuarioId
                && account.CarteiraId == walletId, cancellationToken))
            throw new KeyNotFoundException("Conta manual não encontrada nesta carteira.");

        var link = await _dbContext.PluggyAccountLinks.SingleOrDefaultAsync(existing =>
            existing.UsuarioId == usuarioId && existing.ConnectionId == request.ConnectionId
            && existing.AccountId == request.AccountId, cancellationToken);
        if (!request.ContaFinanceiraId.HasValue)
        {
            if (link is not null) _dbContext.PluggyAccountLinks.Remove(link);
        }
        else if (link is null)
            _dbContext.PluggyAccountLinks.Add(new PluggyAccountLink(
                usuarioId, request.ConnectionId, request.AccountId, request.ContaFinanceiraId.Value));
        else
            link.Vincular(request.ContaFinanceiraId.Value);

        await _dbContext.SaveChangesAsync(cancellationToken);
        source.LinkedContaFinanceiraId = request.ContaFinanceiraId;
        return source;
    }

    public async Task<PluggyInvestmentAssetsOverviewDTO> ObterAtivosInvestimentoAsync(
        string usuarioId,
        Guid? connectionId = null,
        bool retryFailed = false,
        CancellationToken cancellationToken = default,
        Guid? carteiraId = null)
    {
        var walletId = await ObterCarteiraIdAsync(usuarioId, carteiraId, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var query = _dbContext.PluggyConnections.Where(connection => connection.UsuarioId == usuarioId && connection.CarteiraId == walletId);
        if (connectionId.HasValue)
            query = query.Where(connection => connection.Id == connectionId.Value);
        var connections = await query.OrderBy(connection => connection.InstitutionName).ToListAsync(cancellationToken);
        if (connectionId.HasValue && connections.Count == 0)
            throw new KeyNotFoundException("Conexão bancária não encontrada para este usuário.");

        foreach (var connection in connections)
        {
            var refresh = PluggyInvestmentAssetRefreshPolicy.Evaluate(
                connection.InvestmentAssetsSyncStatus,
                connection.InvestmentAssetsLastAttemptAt,
                connection.InvestmentAssetsLastSuccessAt,
                now,
                retryFailed,
                InvestmentAssetsRefreshInterval,
                InvestmentAssetsRetryInterval);
            if (!refresh.ShouldSynchronize)
                continue;

            var syncLock = InvestmentAssetLocks.GetOrAdd(connection.Id, _ => new SemaphoreSlim(1, 1));
            await syncLock.WaitAsync(cancellationToken);
            try
            {
                // Another request on this API instance may have refreshed while this request waited.
                await _dbContext.Entry(connection).ReloadAsync(cancellationToken);
                now = DateTimeOffset.UtcNow;
                refresh = PluggyInvestmentAssetRefreshPolicy.Evaluate(
                    connection.InvestmentAssetsSyncStatus,
                    connection.InvestmentAssetsLastAttemptAt,
                    connection.InvestmentAssetsLastSuccessAt,
                    now,
                    retryFailed,
                    InvestmentAssetsRefreshInterval,
                    InvestmentAssetsRetryInterval);
                if (!refresh.ShouldSynchronize)
                    continue;

                await SincronizarAtivosInvestimentoAsync(usuarioId, walletId, connection, now, cancellationToken);
            }
            finally
            {
                syncLock.Release();
            }
        }

        var snapshots = await _dbContext.PluggyInvestmentAssetSnapshots.AsNoTracking()
            .Where(asset => asset.UsuarioId == usuarioId && asset.IsCurrent
                && (!connectionId.HasValue || asset.ConnectionId == connectionId.Value))
            .ToListAsync(cancellationToken);
        var links = await _dbContext.PluggyInvestmentAssetLinks.AsNoTracking()
            .Where(link => link.UsuarioId == usuarioId
                && (!connectionId.HasValue || link.ConnectionId == connectionId.Value))
            .ToDictionaryAsync(link => $"{link.PluggyItemId}:{link.ExternalInvestmentId}", cancellationToken);
        var investments = await _dbContext.Investimentos.AsNoTracking()
            .Include(investment => investment.AlocacoesObjetivos)
                .ThenInclude(allocation => allocation.GrupoObjetivoInvestimento)
            .Where(investment => investment.UsuarioId == usuarioId && investment.Ativo)
            .ToListAsync(cancellationToken);
        var connectionById = connections.ToDictionary(connection => connection.Id);
        var assets = snapshots.Where(snapshot => connectionById.ContainsKey(snapshot.ConnectionId))
            .Select(snapshot => MapAssetPreview(snapshot, connectionById[snapshot.ConnectionId], links, investments, now))
            .ToList();
        var connectionStates = connections.Select(connection =>
        {
            var count = assets.Count(asset => asset.ConnectionId == connection.Id);
            var status = connection.InvestmentAssetsSyncStatus;
            if (status == "current" && count == 0) status = "empty";
            if (status == "loading" && connection.InvestmentAssetsLastAttemptAt.HasValue)
                status = "stale";
            var refresh = PluggyInvestmentAssetRefreshPolicy.Evaluate(
                status,
                connection.InvestmentAssetsLastAttemptAt,
                connection.InvestmentAssetsLastSuccessAt,
                now,
                retryFailed,
                InvestmentAssetsRefreshInterval,
                InvestmentAssetsRetryInterval);
            return new PluggyInvestmentAssetConnectionDTO
            {
                ConnectionId = connection.Id,
                InstitutionName = connection.InstitutionName,
                HasInvestmentProduct = connection.HasInvestmentProduct ?? false,
                Status = status,
                LastAttemptAt = connection.InvestmentAssetsLastAttemptAt,
                LastSuccessAt = connection.InvestmentAssetsLastSuccessAt,
                NextRefreshAt = refresh.NextRefreshAt,
                RetryAfterAt = refresh.RetryAfterAt,
                Message = connection.InvestmentAssetsSyncMessage,
                AssetCount = count
            };
        }).ToList();

        return new PluggyInvestmentAssetsOverviewDTO { GeneratedAt = now, Connections = connectionStates, Assets = assets };
    }

    private async Task SincronizarAtivosInvestimentoAsync(
        string usuarioId,
        Guid carteiraId,
        PluggyConnection connection,
        DateTimeOffset attemptedAt,
        CancellationToken cancellationToken)
    {
        try
        {
            var apiKey = await ObterApiKeyAsync(usuarioId, carteiraId, cancellationToken);
            connection.RegistrarTentativaAtivos(attemptedAt);
            await _dbContext.SaveChangesAsync(cancellationToken);
            var itemId = Guid.Parse(connection.PluggyItemId);
            var item = await ObterItemAsync(apiKey, itemId, cancellationToken);
            ValidarItemPessoal(usuarioId, carteiraId, item);
            var hasInvestmentProduct = item.Products.Any(product =>
                string.Equals(product, "INVESTMENTS", StringComparison.OrdinalIgnoreCase));
            var positions = hasInvestmentProduct
                ? await ConsultarPosicoesInvestimentoAsync(apiKey, connection, cancellationToken)
                : Array.Empty<PluggyInvestmentAssetDTO>();

            // Save the complete paginated result together. A failed page leaves the prior snapshot intact.
            var existing = await _dbContext.PluggyInvestmentAssetSnapshots
                .Where(asset => asset.UsuarioId == usuarioId && asset.ConnectionId == connection.Id)
                .ToListAsync(cancellationToken);
            foreach (var snapshot in existing) snapshot.MarcarAusente();
            var bySource = existing.ToDictionary(asset => asset.ExternalInvestmentId, StringComparer.Ordinal);
            foreach (var position in positions)
            {
                if (!bySource.TryGetValue(position.InvestmentId, out var snapshot))
                {
                    snapshot = new PluggyInvestmentAssetSnapshot(usuarioId, connection.Id,
                        connection.PluggyItemId, position.InvestmentId, position.Name, position.Type,
                        position.Subtype, position.Code, position.Isin, position.Balance,
                        position.CurrencyCode, position.Quantity, position.CurrentUnitQuote,
                        position.OriginalAmount, position.PositionDate, position.PurchaseDate,
                        position.Issuer, position.IssuerCnpj, position.Status, attemptedAt);
                    _dbContext.PluggyInvestmentAssetSnapshots.Add(snapshot);
                }
                else
                {
                    snapshot.Atualizar(connection.Id, connection.PluggyItemId, position.InvestmentId,
                        position.Name, position.Type, position.Subtype, position.Code, position.Isin,
                        position.Balance, position.CurrencyCode, position.Quantity, position.CurrentUnitQuote,
                        position.OriginalAmount, position.PositionDate, position.PurchaseDate,
                        position.Issuer, position.IssuerCnpj, position.Status, attemptedAt);
                }
            }

            connection.RegistrarSucessoAtivos(attemptedAt, hasInvestmentProduct);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (PluggyConfigurationException exception)
        {
            connection.RegistrarErroConfiguracaoAtivos(exception.Message);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is PluggyIntegrationException
            or PluggyConsentExpiredException or HttpRequestException)
        {
            connection.RegistrarFalhaAtivos(attemptedAt, exception.Message);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    private static PluggyInvestmentAssetPreviewDTO MapAssetPreview(
        PluggyInvestmentAssetSnapshot asset,
        PluggyConnection connection,
        IReadOnlyDictionary<string, PluggyInvestmentAssetLink> links,
        IReadOnlyList<Investimento> investments,
        DateTimeOffset now)
    {
        var snapshotToken = asset.FetchedAt.ToString("O", CultureInfo.InvariantCulture);
        links.TryGetValue($"{asset.PluggyItemId}:{asset.ExternalInvestmentId}", out var link);
        var isStale = connection.InvestmentAssetsSyncStatus == "stale"
            || now - asset.FetchedAt >= InvestmentAssetsRefreshInterval;
        var canReconcile = asset.CurrencyCode == "BRL" && asset.Balance > 0 && !isStale;
        var candidates = PluggyInvestmentAssetMatcher.FindCandidates(asset, investments)
            .Select(match => new PluggyInvestmentAssetCandidateDTO
            {
                InvestmentId = match.Investment.Id,
                Name = match.Investment.Nome,
                Type = match.Investment.Tipo,
                Code = match.Investment.CodigoAtivo,
                Isin = match.Investment.Isin,
                Reason = match.Reason,
                ValueDifference = match.ValueDifference,
                ValueDifferencePercent = match.ValueDifferencePercent,
                Descricao = match.Investment.Descricao,
                Quantidade = match.Investment.Quantidade,
                PrecoMedio = match.Investment.PrecoMedio,
                ValorAtual = match.Investment.ValorAtual,
                PrecoUnitarioAtual = match.Investment.PrecoUnitarioAtual,
                DataInvestimento = match.Investment.DataInvestimento,
                MesReferencia = match.Investment.MesReferencia,
                ReceitaRecorrenteId = match.Investment.ReceitaRecorrenteId,
                GrupoObjetivoId = match.Investment.GrupoObjetivoInvestimentoId,
                AlocacoesObjetivos = match.Investment.AlocacoesObjetivos.Select(allocation => new InvestimentoAlocacaoObjetivoResponse
                {
                    GrupoObjetivoId = allocation.GrupoObjetivoInvestimentoId,
                    NomeObjetivo = allocation.GrupoObjetivoInvestimento.Nome,
                    Destino = allocation.Destino,
                    ValorAlocado = allocation.ValorAlocado
                }).ToList(),
                TipoAtivo = match.Investment.TipoAtivo?.ToString(),
                CanReplace = match.Investment.Ativo && !links.Values.Any(linked => linked.InvestimentoId == match.Investment.Id),
                CannotReplaceReason = !match.Investment.Ativo ? "Investimentos inativos não podem ser atualizados."
                    : links.Values.Any(linked => linked.InvestimentoId == match.Investment.Id)
                        ? "Este investimento representa mais de uma posição vinculada; mantenha os dados agregados."
                        : null
            }).ToList();

        return new PluggyInvestmentAssetPreviewDTO
        {
            InvestmentId = asset.ExternalInvestmentId,
            ItemId = asset.PluggyItemId,
            ConnectionId = asset.ConnectionId,
            InstitutionName = connection.InstitutionName,
            Name = asset.Name,
            Type = asset.Type,
            Subtype = asset.Subtype,
            Code = asset.Code,
            Isin = asset.Isin,
            Balance = asset.Balance,
            CurrencyCode = asset.CurrencyCode,
            Quantity = asset.Quantity,
            CurrentUnitQuote = asset.CurrentUnitQuote,
            OriginalAmount = asset.OriginalAmount,
            PositionDate = asset.PositionDate,
            PurchaseDate = asset.PurchaseDate,
            Issuer = asset.Issuer,
            IssuerCnpj = asset.IssuerCnpj,
            Status = asset.Status,
            SourceUpdatedAt = connection.LastUpdatedAt,
            SnapshotToken = snapshotToken,
            IsStale = isStale,
            CanReconcile = canReconcile,
            ReconcileUnavailableReason = asset.CurrencyCode != "BRL" ? "A conversão desta moeda não está disponível."
                : asset.Balance <= 0 ? "A posição não possui saldo atual positivo."
                : isStale ? "Atualize a instituição antes de cadastrar ou substituir."
                : null,
            LinkedInvestmentId = link?.InvestimentoId,
            LinkedInvestmentName = link is null ? null : investments.FirstOrDefault(i => i.Id == link.InvestimentoId)?.Nome,
            Candidates = candidates
        };
    }

    public async Task<PluggyInvestmentAssetReconciliationResultDTO> ReconciliarAtivoInvestimentoAsync(
        string usuarioId,
        PluggyInvestmentAssetReconciliationRequestDTO request,
        CancellationToken cancellationToken = default,
        Guid? carteiraId = null)
    {
        var walletId = await ObterCarteiraIdAsync(usuarioId, carteiraId, cancellationToken);
        if (request is null || request.ConnectionId == Guid.Empty
            || string.IsNullOrWhiteSpace(request.ExternalInvestmentId)
            || string.IsNullOrWhiteSpace(request.SnapshotToken))
            throw new ArgumentException("A posição Open Finance e seu snapshot são obrigatórios.");
        if (request.Action is not ("link" or "replace" or "create"))
            throw new ArgumentException("Escolha uma ação válida para a posição de investimento.");

        await using var scope = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var connection = await _dbContext.PluggyConnections.SingleOrDefaultAsync(
            entry => entry.Id == request.ConnectionId && entry.UsuarioId == usuarioId && entry.CarteiraId == walletId, cancellationToken)
            ?? throw new KeyNotFoundException("Conexão bancária não encontrada para este usuário.");
        var asset = await _dbContext.PluggyInvestmentAssetSnapshots.SingleOrDefaultAsync(
            entry => entry.UsuarioId == usuarioId && entry.ConnectionId == connection.Id
                && entry.PluggyItemId == connection.PluggyItemId
                && entry.ExternalInvestmentId == request.ExternalInvestmentId && entry.IsCurrent,
            cancellationToken)
            ?? throw new PluggyInvestmentAssetConflictException("snapshot_not_found", "Atualize os ativos e tente novamente.");
        if (!string.Equals(asset.FetchedAt.ToString("O", CultureInfo.InvariantCulture), request.SnapshotToken, StringComparison.Ordinal))
            throw new PluggyInvestmentAssetConflictException("snapshot_changed", "Os dados da instituição mudaram. Atualize a prévia e revise novamente.");
        if (request.Action != "link" && (connection.InvestmentAssetsSyncStatus == "stale"
            || DateTimeOffset.UtcNow - asset.FetchedAt >= InvestmentAssetsRefreshInterval))
            throw new PluggyInvestmentAssetConflictException("snapshot_stale", "Atualize a instituição antes de cadastrar ou substituir este ativo.");
        if (request.Action != "link" && (asset.CurrencyCode != "BRL" || asset.Balance <= 0))
            throw new PluggyInvestmentAssetConflictException("asset_not_writable", "Esta posição não pode ser cadastrada ou substituída com os dados atuais.");

        var currentLink = await _dbContext.PluggyInvestmentAssetLinks.SingleOrDefaultAsync(
            link => link.UsuarioId == usuarioId && link.PluggyItemId == connection.PluggyItemId
                && link.ExternalInvestmentId == asset.ExternalInvestmentId,
            cancellationToken);
        if (currentLink is not null)
        {
            if (currentLink.Action == request.Action
                && (request.Action == "create" || currentLink.InvestimentoId == request.TargetInvestmentId))
                return new PluggyInvestmentAssetReconciliationResultDTO
                {
                    ExternalInvestmentId = asset.ExternalInvestmentId,
                    Action = currentLink.Action,
                    InvestmentId = currentLink.InvestimentoId,
                    RegisteredAt = currentLink.RegisteredAt
                };
            throw new PluggyInvestmentAssetConflictException("already_linked", "Esta posição já foi reconciliada. Atualize a prévia para ver o vínculo existente.");
        }

        Guid investmentId;
        if (request.Action == "create")
        {
            if (request.Investment is null || request.Investment.OperacaoId == Guid.Empty)
                throw new ArgumentException("Revise os dados disponíveis e informe os campos obrigatórios do investimento.");
            if (!request.ConfirmPossibleDuplicate)
            {
                var manualInvestments = await _dbContext.Investimentos.AsNoTracking()
                    .Where(investment => investment.UsuarioId == usuarioId && investment.Ativo)
                    .ToListAsync(cancellationToken);
                if (PluggyInvestmentAssetMatcher.FindCandidates(asset, manualInvestments).Count > 0)
                    throw new PluggyInvestmentAssetConflictException("duplicate_confirmation_required",
                        "Encontramos um possível investimento já cadastrado. Revise a correspondência ou confirme o cadastro de outro ativo.");
            }
            investmentId = (await _investimentoService.CriarInvestimentoAsync(request.Investment)).Id;
        }
        else
        {
            if (!request.TargetInvestmentId.HasValue || request.TargetInvestmentId.Value == Guid.Empty)
                throw new ArgumentException("Selecione um investimento da sua carteira.");
            Investimento local;
            try { local = await _investimentoService.GetInvestimentoByIdAsync(request.TargetInvestmentId.Value); }
            catch (InvalidOperationException) { throw new KeyNotFoundException("Investimento não encontrado para este usuário."); }

            if (string.IsNullOrWhiteSpace(request.ExpectedLocalName) || request.ExpectedLocalValue is null
                || !string.Equals(local.Nome, request.ExpectedLocalName, StringComparison.Ordinal)
                || local.ValorAtual != request.ExpectedLocalValue.Value)
                throw new PluggyInvestmentAssetConflictException("local_asset_changed", "O investimento local mudou desde a prévia. Atualize e revise novamente.");

            var alreadyRepresentsAnotherPosition = await _dbContext.PluggyInvestmentAssetLinks
                .AnyAsync(link => link.UsuarioId == usuarioId && link.InvestimentoId == local.Id
                    && (link.PluggyItemId != asset.PluggyItemId || link.ExternalInvestmentId != asset.ExternalInvestmentId),
                    cancellationToken);

            if (request.Action == "replace")
            {
                if (alreadyRepresentsAnotherPosition)
                    throw new PluggyInvestmentAssetConflictException("aggregate_position", "Este investimento já está associado a outra posição. Vincule sem alterar para preservar o valor agregado.");
                if (!local.Ativo)
                    throw new PluggyInvestmentAssetConflictException("local_asset_changed", "Investimentos inativos não podem ser atualizados.");
                if (request.Investment is null)
                    throw new ArgumentException("Revise os dados do investimento antes de confirmar a substituição.");
                await _investimentoService.AtualizarInvestimentoAsync(local.Id, new AtualizarInvestimentoRequest
                {
                    Nome = request.Investment.Nome,
                    Descricao = request.Investment.Descricao,
                    Tipo = request.Investment.Tipo,
                    Quantidade = request.Investment.Quantidade,
                    PrecoMedio = request.Investment.PrecoMedio,
                    CodigoAtivo = request.Investment.CodigoAtivo,
                    Isin = request.Investment.Isin,
                    PrecoUnitarioAtual = request.Investment.PrecoUnitarioAtual,
                    ValorAtual = request.Investment.ValorAtual,
                    DataInvestimento = request.Investment.DataInvestimento,
                    MesReferencia = request.Investment.MesReferencia,
                    ReceitaRecorrenteId = request.Investment.ReceitaRecorrenteId,
                    GrupoObjetivoId = request.Investment.GrupoObjetivoId,
                    AlocacoesObjetivos = request.Investment.AlocacoesObjetivos,
                    TipoAtivo = request.Investment.TipoAtivo
                });
            }
            // Completing metadata is part of the confirmed association, in the same transaction.
            // An aggregate position must not inherit the identity of just one of its sources.
            if (!alreadyRepresentsAnotherPosition && local.CompletarIdentificadoresAtivo(asset.Code, asset.Isin))
                await _investimentoService.AtualizarAsync(local);
            investmentId = local.Id;
        }

        var link = new PluggyInvestmentAssetLink(usuarioId, connection.Id, connection.PluggyItemId,
            asset.ExternalInvestmentId, investmentId, request.Action, DateTimeOffset.UtcNow);
        _dbContext.PluggyInvestmentAssetLinks.Add(link);
        await _dbContext.SaveChangesAsync(cancellationToken);
        await scope.CommitAsync(cancellationToken);
        return new PluggyInvestmentAssetReconciliationResultDTO
        {
            ExternalInvestmentId = asset.ExternalInvestmentId,
            Action = request.Action,
            InvestmentId = investmentId,
            RegisteredAt = link.RegisteredAt
        };
    }

    private async Task<IReadOnlyList<PluggyInvestmentAssetDTO>> ConsultarPosicoesInvestimentoAsync(
        string apiKey,
        PluggyConnection connection,
        CancellationToken cancellationToken)
    {
        const int pageSize = 500;
        var positions = new Dictionary<string, PluggyInvestmentAssetDTO>(StringComparer.Ordinal);

        for (var pageNumber = 1; ; pageNumber++)
        {
            var path = "investments"
                + $"?itemId={Uri.EscapeDataString(connection.PluggyItemId)}"
                + $"&page={pageNumber}&pageSize={pageSize}";
            var page = await ObterAsync<PluggyPage<PluggyInvestmentAssetDTO>>(
                path,
                apiKey,
                "Não foi possível carregar os ativos de investimento da instituição.",
                cancellationToken);

            foreach (var position in page.Results ?? [])
            {
                if (string.IsNullOrWhiteSpace(position.InvestmentId)
                    || !string.Equals(position.ItemId, connection.PluggyItemId, StringComparison.Ordinal))
                    throw new PluggyIntegrationException("A Pluggy retornou uma posição sem identificador ou de outra conexão.");

                position.ConnectionId = connection.Id;
                position.InstitutionName = connection.InstitutionName;
                position.SourceUpdatedAt = connection.LastUpdatedAt;
                positions[position.InvestmentId] = position;
            }

            if (pageNumber >= Math.Max(page.TotalPages, 1) || page.Results.Count == 0)
                break;
        }

        return positions.Values.ToArray();
    }

    public async Task<IReadOnlyList<PluggyTransactionPreviewDTO>> ListarTransacoesPreviewAsync(
        string usuarioId,
        CancellationToken cancellationToken = default,
        Guid? carteiraId = null)
    {
        var walletId = await ObterCarteiraIdAsync(usuarioId, carteiraId, cancellationToken);
        var accounts = await ListarContasAsync(usuarioId, cancellationToken, walletId);
        if (accounts.Count == 0)
            return Array.Empty<PluggyTransactionPreviewDTO>();

        return await ListarTransacoesParaContasAsync(
            usuarioId,
            walletId,
            accounts,
            DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(-30)),
            DateOnly.FromDateTime(DateTime.UtcNow.Date),
            cancellationToken,
            targetType: null);
    }

    public async Task<IReadOnlyList<PluggyProviderCategoryDTO>> ListarCategoriasAsync(
        string usuarioId,
        CancellationToken cancellationToken = default,
        Guid? carteiraId = null)
    {
        var walletId = await ObterCarteiraIdAsync(usuarioId, carteiraId, cancellationToken);
        var apiKey = await ObterApiKeyAsync(usuarioId, walletId, cancellationToken);
        var categories = new List<PluggyProviderCategoryDTO>();
        var pageNumber = 1;
        var totalPages = 1;

        while (pageNumber <= totalPages)
        {
            var page = await ObterAsync<PluggyPage<PluggyProviderCategoryResponse>>(
                $"categories?pageSize=500&page={pageNumber}",
                apiKey,
                "Não foi possível carregar as categorias da Pluggy.",
                cancellationToken);

            foreach (var category in page.Results ?? [])
            {
                if (string.IsNullOrWhiteSpace(category.Id) || string.IsNullOrWhiteSpace(category.Description))
                    continue;
                categories.Add(new PluggyProviderCategoryDTO
                {
                    Id = category.Id,
                    Description = category.Description,
                    DescriptionTranslated = category.DescriptionTranslated,
                    ParentId = category.ParentId,
                    ParentDescription = category.ParentDescription
                });
            }

            totalPages = Math.Max(page.TotalPages, 1);
            if (page.Results.Count == 0) break;
            pageNumber++;
        }

        return categories;
    }

    public async Task<PluggyOverviewDTO> ObterVisaoGeralAsync(
        string usuarioId,
        PluggyOverviewFilterDTO filtro,
        CancellationToken cancellationToken = default,
        Guid? carteiraId = null)
    {
        var walletId = await ObterCarteiraIdAsync(usuarioId, carteiraId, cancellationToken);
        filtro ??= new PluggyOverviewFilterDTO();
        if (!string.IsNullOrWhiteSpace(filtro.TargetType)
            && !string.Equals(filtro.TargetType, "investment", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(filtro.TargetType, "revenue", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("O tipo de destino Open Finance não é válido.");

        var hoje = DateOnly.FromDateTime(DateTime.UtcNow.Date);
        var primeiroDiaDisponivel = hoje.AddDays(-30);
        var inicio = filtro.From.HasValue && filtro.From.Value > primeiroDiaDisponivel
            ? filtro.From.Value
            : primeiroDiaDisponivel;
        var fim = filtro.To.HasValue && filtro.To.Value < hoje ? filtro.To.Value : hoje;
        if (filtro.From.HasValue && filtro.To.HasValue && filtro.From.Value > filtro.To.Value)
            throw new ArgumentException("A data inicial deve ser anterior ou igual à data final.");

        var todasContas = await ListarContasAsync(usuarioId, cancellationToken, walletId);
        var contas = todasContas
            .Where(account => !filtro.ConnectionId.HasValue || account.ConnectionId == filtro.ConnectionId.Value)
            .Where(account => string.IsNullOrWhiteSpace(filtro.AccountId)
                || string.Equals(account.AccountId, filtro.AccountId, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var transacoes = contas.Length == 0 || inicio > fim
            ? Array.Empty<PluggyTransactionPreviewDTO>()
            : await ListarTransacoesParaContasAsync(usuarioId, walletId, contas, inicio, fim, cancellationToken, filtro.TargetType);

        var saldos = contas
            .Where(account => account.Balance.HasValue)
            .GroupBy(account => new
            {
                CurrencyCode = NormalizarMoeda(account.CurrencyCode),
                AccountType = NormalizarTipoConta(account.Type)
            })
            .Select(group => new PluggyBalanceGroupDTO
            {
                CurrencyCode = group.Key.CurrencyCode,
                AccountType = group.Key.AccountType,
                Balance = decimal.Round(group.Sum(account => account.Balance!.Value), 2, MidpointRounding.AwayFromZero),
                AccountCount = group.Count()
            })
            .OrderBy(group => group.CurrencyCode)
            .ThenBy(group => group.AccountType)
            .ToArray();

        return new PluggyOverviewDTO
        {
            GeneratedAt = DateTimeOffset.UtcNow,
            SourceUpdatedAt = contas.Where(account => account.LastUpdatedAt.HasValue)
                .Select(account => account.LastUpdatedAt)
                .Max(),
            Accounts = contas,
            BalancesByCurrencyAndType = saldos,
            Transactions = transacoes
        };
    }

    private async Task<IReadOnlyList<PluggyTransactionPreviewDTO>> ListarTransacoesParaContasAsync(
        string usuarioId,
        Guid carteiraId,
        IReadOnlyCollection<PluggyAccountDTO> accounts,
        DateOnly dataInicial,
        DateOnly dataFinal,
        CancellationToken cancellationToken,
        string? targetType)
    {
        var apiKey = await ObterApiKeyAsync(usuarioId, carteiraId, cancellationToken);
        var categoryMappings = targetType is null
            ? await _dbContext.PluggyExpenseCategoryMappings.AsNoTracking()
                .Where(mapping => mapping.UsuarioId == usuarioId)
                .ToDictionaryAsync(mapping => mapping.ProviderCategoryId, StringComparer.Ordinal, cancellationToken)
            : new Dictionary<string, PluggyExpenseCategoryMapping>(StringComparer.Ordinal);
        var dateFrom = dataInicial.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var dateTo = dataFinal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var transactions = new List<PluggyTransactionPreviewDTO>();

        foreach (var account in accounts)
        {
            var path = "v2/transactions"
                + $"?accountId={Uri.EscapeDataString(account.AccountId)}"
                + $"&dateFrom={dateFrom}&dateTo={dateTo}";
            var requestedPaths = new HashSet<string>(StringComparer.Ordinal);
            while (!string.IsNullOrWhiteSpace(path))
            {
                if (!requestedPaths.Add(path))
                    throw new PluggyIntegrationException("A instituição retornou uma paginação repetida para as transações.");

                var page = await ObterAsync<PluggyCursorPage<PluggyTransaction>>(
                    path,
                    apiKey,
                    "Não foi possível carregar as transações da instituição.",
                    cancellationToken);

                foreach (var transaction in page.Results ?? [])
                {
                    var suggestedAmountBrl = ObterValorParaCadastro(
                        transaction.Amount,
                        transaction.CurrencyCode,
                        transaction.AmountInAccountCurrency,
                        account.CurrencyCode);
                    var classification = PluggyTransactionClassifier.Classify(new PluggyTransactionClassificationInput
                    {
                        Type = transaction.Type,
                        Status = transaction.Status,
                        OperationType = transaction.OperationType,
                        OperationTypeAdditionalInfo = transaction.OperationTypeAdditionalInfo,
                        Category = transaction.Category,
                        CategoryId = TextoMetadado(transaction.CategoryId),
                        Description = transaction.Description,
                        AccountType = account.Type,
                        MerchantName = TextoMetadado(transaction.Merchant?.Name),
                        MerchantCategory = TextoMetadado(transaction.Merchant?.Category),
                        CreditCardBillId = TextoMetadado(transaction.CreditCardMetadata?.BillId),
                        PaymentMethod = TextoMetadado(transaction.PaymentData?.Method),
                        PaymentReason = TextoMetadado(transaction.PaymentData?.Reason),
                        PaymentReceiver = TextoMetadado(transaction.PaymentData?.Receiver)
                    });
                    transactions.Add(new PluggyTransactionPreviewDTO
                    {
                        TransactionId = transaction.Id,
                        ConnectionId = account.ConnectionId,
                        AccountId = account.AccountId,
                        InstitutionName = account.InstitutionName,
                        AccountName = account.Name,
                        AccountOriginalName = account.OriginalName,
                        LinkedContaFinanceiraId = account.LinkedContaFinanceiraId,
                        Category = transaction.Category,
                        CategoryId = TextoMetadado(transaction.CategoryId),
                        MappedCategoryId = ObterCategoriaMapeada(transaction, categoryMappings)?.IdCategoria,
                        RequiresCategoryConfirmation = CategoriaExigeConfirmacao(transaction, categoryMappings),
                        Date = transaction.Date,
                        Description = string.IsNullOrWhiteSpace(transaction.Description)
                            ? "Transação bancária"
                            : transaction.Description,
                        Amount = transaction.Amount,
                        CurrencyCode = string.IsNullOrWhiteSpace(transaction.CurrencyCode) ? "BRL" : transaction.CurrencyCode,
                        AmountInAccountCurrency = transaction.AmountInAccountCurrency,
                        AccountCurrencyCode = string.IsNullOrWhiteSpace(account.CurrencyCode) ? "BRL" : account.CurrencyCode,
                        Direction = NormalizarDirecao(transaction.Type),
                        OperationType = transaction.OperationType,
                        Classification = classification.Classification,
                        ClassificationReason = classification.Reason,
                        Status = transaction.Status,
                        Importable = suggestedAmountBrl.HasValue,
                        SuggestedAmountBrl = suggestedAmountBrl,
                        ImportUnavailableReason = suggestedAmountBrl.HasValue
                            ? null
                            : "A conta ou o valor da transação não possui uma equivalência confiável em reais."
                    });
                }

                path = string.IsNullOrWhiteSpace(page.Next)
                    ? string.Empty
                    : "v2/transactions" + page.Next;
            }
        }

        var latestTransactions = transactions
            .OrderByDescending(transaction => transaction.Date)
            .Where(transaction => PluggyTransactionClassifier.IsAvailableInTarget(
                transaction.Classification,
                targetType,
                transaction.ClassificationReason))
            .Where(transaction => !string.Equals(targetType, "revenue", StringComparison.OrdinalIgnoreCase)
                || string.Equals(transaction.Direction, "CREDIT", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var targetTransactions = latestTransactions;
        await AnexarSituacaoCadastroAsync(usuarioId, carteiraId, targetTransactions, cancellationToken, targetType);
        return targetTransactions;
    }

    public async Task<PluggyTransactionImportResultDTO> ImportarTransacaoAsync(
        string usuarioId,
        PluggyTransactionImportRequestDTO request,
        CancellationToken cancellationToken = default,
        Guid? carteiraId = null)
    {
        var walletId = await ObterCarteiraIdAsync(usuarioId, carteiraId, cancellationToken);
        if (request is null)
            throw new ArgumentException("Os dados de cadastro são obrigatórios.");
        if (string.IsNullOrWhiteSpace(request.TransactionId))
            throw new ArgumentException("A transação de origem é obrigatória.");
        if (request.RecordType is not ("expense" or "revenue"))
            throw new ArgumentException("Escolha cadastrar como despesa ou receita.");
        if (string.IsNullOrWhiteSpace(request.Description))
            throw new ArgumentException("A descrição é obrigatória.");
        if (request.Amount <= 0)
            throw new ArgumentException("O valor deve ser maior que zero.");
        if (request.Date == default)
            throw new ArgumentException("A data é obrigatória.");
        if (request.RecordType == "expense")
            ValidarSelecaoCategoria(request.IdCategoria, request.NewCategoryDescription, request.NewCategoryParentId);
        else if (!string.IsNullOrWhiteSpace(request.NewCategoryDescription) || request.NewCategoryParentId.HasValue)
            throw new ArgumentException("Categorias novas só podem ser usadas ao cadastrar uma despesa.");
        if (!request.IdContaFinanceira.HasValue || request.IdContaFinanceira.Value == Guid.Empty
            || !await _dbContext.ContaFinanceira.AnyAsync(account =>
                account.Id == request.IdContaFinanceira.Value
                && account.UsuarioId == usuarioId
                && account.CarteiraId == walletId,
                cancellationToken))
            throw new ArgumentException("Selecione uma conta financeira pertencente à carteira selecionada.");

        var source = (await ListarTransacoesPreviewAsync(usuarioId, cancellationToken, walletId))
            .SingleOrDefault(transaction => string.Equals(
                transaction.TransactionId,
                request.TransactionId,
                StringComparison.Ordinal));
        if (source is null)
            throw new KeyNotFoundException("A transação não foi encontrada nas conexões Meu Pluggy deste usuário.");
        if (request.RecordType == "expense"
            && !PodeReconciliarComoDespesa(source, request.ReviewedClassification))
            throw new PluggyTransactionNotImportableException(
                "Esta transação não foi classificada como despesa de consumo ou ainda não teve sua natureza confirmada.");
        if (request.RecordType == "revenue"
            && !PodeReconciliarComoReceita(source, request.ReviewedClassification))
            throw new PluggyTransactionNotImportableException(
                "Esta transação não foi classificada como receita ou ainda não teve sua natureza confirmada.");
        if (!source.Importable)
            throw new PluggyTransactionNotImportableException(
                source.ImportUnavailableReason ?? "Esta transação não pode ser cadastrada como valor em reais.");

        var existing = await _dbContext.PluggyTransactionImports
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.UsuarioId == usuarioId && item.TransactionId == source.TransactionId,
                cancellationToken);
        if (existing is not null)
            throw new PluggyTransactionAlreadyRegisteredException(existing);

        var value = decimal.Round(request.Amount, 2, MidpointRounding.AwayFromZero);
        var date = request.Date.ToDateTime(TimeOnly.MinValue);
        var monthReference = new DateTime(date.Year, date.Month, 1);
        await using var transactionScope = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            Guid recordId;
            if (request.RecordType == "expense")
            {
                if (!request.IdContaFinanceira.HasValue || request.IdContaFinanceira.Value == Guid.Empty)
                    throw new ArgumentException("Selecione a conta financeira da despesa.");

                var categoriasDoUsuario = await _categoriaService.GetAllAsync();
                var categoria = request.IdCategoria.HasValue
                    ? PluggyExpenseCategoryResolver.ResolveExisting(categoriasDoUsuario, request.IdCategoria.Value)
                    : PluggyExpenseCategoryResolver.ResolveNew(
                        categoriasDoUsuario,
                        request.NewCategoryParentId!.Value,
                        request.NewCategoryDescription!);
                if (!categoriasDoUsuario.Any(item => item.Id == categoria.Id))
                    await _categoriaService.AdicionarAsync(categoria);

                var expense = await _despesaService.CriarDespesaAsync(new CriarDespesaRequest
                {
                    Descricao = request.Description.Trim(),
                    Valor = value,
                    Data = date,
                    MesReferencia = monthReference,
                    IdContaFinanceira = request.IdContaFinanceira.Value,
                    IdCategoria = categoria.Id
                });
                recordId = expense.Id;
                request.IdCategoria = categoria.Id;
            }
            else
            {
                if (!request.IdContaFinanceira.HasValue || request.IdContaFinanceira.Value == Guid.Empty)
                    throw new ArgumentException("Selecione a conta financeira da receita.");

                var revenue = await _receitaService.CriarReceitaAsync(new CriarReceitaRequest
                {
                    Descricao = request.Description.Trim(),
                    Valor = value,
                    Data = date,
                    MesReferencia = monthReference,
                    Natureza = request.Natureza,
                    DespesaVinculadaId = request.DespesaVinculadaId,
                    IdCategoria = request.IdCategoria,
                    IdContaFinanceira = request.IdContaFinanceira
                });
                recordId = revenue.Id;
            }

            var registeredAt = DateTimeOffset.UtcNow;
            _dbContext.PluggyTransactionImports.Add(new PluggyTransactionImport(
                usuarioId,
                source.TransactionId,
                source.ConnectionId,
                request.RecordType,
                recordId,
                registeredAt));
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transactionScope.CommitAsync(cancellationToken);

            return new PluggyTransactionImportResultDTO
            {
                TransactionId = source.TransactionId,
                RecordType = request.RecordType,
                RecordId = recordId,
                IdCategoria = request.IdCategoria,
                RegisteredAt = registeredAt
            };
        }
        catch (DbUpdateException)
        {
            await transactionScope.RollbackAsync(cancellationToken);
            _dbContext.ChangeTracker.Clear();
            var concurrentImport = await _dbContext.PluggyTransactionImports
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.UsuarioId == usuarioId && item.TransactionId == source.TransactionId,
                    cancellationToken);
            if (concurrentImport is not null)
                throw new PluggyTransactionAlreadyRegisteredException(concurrentImport);
            throw;
        }
        catch
        {
            await transactionScope.RollbackAsync(cancellationToken);
            _dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<PluggyExpenseReconciliationResultDTO> ReconciliarDespesaAsync(
        string usuarioId,
        PluggyExpenseReconciliationRequestDTO request,
        CancellationToken cancellationToken = default,
        Guid? carteiraId = null)
    {
        var walletId = await ObterCarteiraIdAsync(usuarioId, carteiraId, cancellationToken);
        if (request is null)
            throw new ArgumentException("Os dados de reconciliação são obrigatórios.");
        if (string.IsNullOrWhiteSpace(request.TransactionId))
            throw new ArgumentException("A transação de origem é obrigatória.");
        if (request.Action is not ("create" or "link" or "replace"))
            throw new ArgumentException("Escolha uma ação válida para a despesa.");
        if (request.Action != "create"
            && (!string.IsNullOrWhiteSpace(request.NewCategoryDescription) || request.NewCategoryParentId.HasValue))
            throw new ArgumentException("Categorias novas só podem ser usadas ao cadastrar uma despesa.");

        var source = (await ListarTransacoesPreviewAsync(usuarioId, cancellationToken, walletId))
            .SingleOrDefault(transaction => string.Equals(
                transaction.TransactionId,
                request.TransactionId,
                StringComparison.Ordinal));
        if (source is null)
            throw new KeyNotFoundException("A transação não foi encontrada nas conexões Meu Pluggy deste usuário.");

        var existingSource = await _dbContext.PluggyTransactionImports
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.UsuarioId == usuarioId && item.TransactionId == source.TransactionId,
                cancellationToken);
        if (existingSource is not null)
            throw new PluggyTransactionAlreadyRegisteredException(existingSource);

        if (!PodeReconciliarComoDespesa(source, request.ReviewedClassification))
            throw new PluggyTransactionNotImportableException(
                "Esta transação não foi classificada como despesa de consumo ou ainda não teve sua natureza confirmada.");
        if (!source.Importable)
            throw new PluggyTransactionNotImportableException(
                source.ImportUnavailableReason ?? "Esta transação não possui um valor BRL confiável.");

        if (request.Action == "create")
        {
            ValidarCamposRevisados(request, requireClassification: true);
            if (source.PossibleDuplicateCandidates.Count > 0 && !request.ConfirmPossibleDuplicate)
                throw new PluggyExpenseReconciliationConflictException(
                    "duplicate_confirmation_required",
                    "Há uma possível despesa correspondente. Revise a candidata ou confirme que deseja criar outra.");

            var imported = await ImportarTransacaoAsync(usuarioId, new PluggyTransactionImportRequestDTO
            {
                TransactionId = source.TransactionId,
                RecordType = "expense",
                Description = request.Description!.Trim(),
                Amount = request.Amount!.Value,
                Date = request.Date!.Value,
                IdContaFinanceira = request.IdContaFinanceira,
                IdCategoria = request.IdCategoria,
                NewCategoryDescription = request.NewCategoryDescription,
                NewCategoryParentId = request.NewCategoryParentId,
                ReviewedClassification = request.ReviewedClassification
            }, cancellationToken, walletId);

            return new PluggyExpenseReconciliationResultDTO
            {
                TransactionId = imported.TransactionId,
                Action = "create",
                RecordType = "expense",
                RecordId = imported.RecordId,
                IdCategoria = imported.IdCategoria,
                RegisteredAt = imported.RegisteredAt
            };
        }

        if (!request.TargetExpenseId.HasValue || request.TargetExpenseId.Value == Guid.Empty)
            throw new ArgumentException("Selecione a despesa manual que deseja manter ou substituir.");

        var candidate = source.PossibleDuplicateCandidates
            .SingleOrDefault(item => item.RecordId == request.TargetExpenseId.Value);
        if (candidate is null)
            throw new PluggyExpenseReconciliationConflictException(
                "candidate_changed",
                "A correspondência não está mais disponível. Atualize a lista e revise novamente.");
        if (string.IsNullOrWhiteSpace(request.ExpectedDescription)
            || !request.ExpectedDate.HasValue
            || !request.ExpectedAmount.HasValue
            || !CandidatoCorrespondeAoSnapshot(
                candidate,
                request.ExpectedDescription,
                request.ExpectedDate.Value,
                request.ExpectedAmount.Value))
            throw new PluggyExpenseReconciliationConflictException(
                "candidate_changed",
                "A despesa mudou desde que foi exibida. Atualize a lista e revise novamente.");
        if (!candidate.CanLink)
            throw new PluggyExpenseReconciliationConflictException(
                "target_already_linked",
                "Esta despesa já representa outra transação Open Finance.");

        if (request.Action == "replace")
        {
            ValidarCamposRevisados(request, requireClassification: false);
            if (!candidate.CanReplace)
                throw new PluggyTransactionNotImportableException(
                    candidate.CannotReplaceReason ?? "Esta despesa não pode ser substituída com segurança.");
        }

        await using var transactionScope = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        try
        {
            var concurrentSource = await _dbContext.PluggyTransactionImports
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.UsuarioId == usuarioId && item.TransactionId == source.TransactionId,
                    cancellationToken);
            if (concurrentSource is not null)
                throw new PluggyTransactionAlreadyRegisteredException(concurrentSource);

            var expense = await _dbContext.Despesas
                .SingleOrDefaultAsync(
                    item => item.Id == request.TargetExpenseId.Value
                        && item.UsuarioId == usuarioId
                        && item.ContaFinanceira.CarteiraId == walletId,
                    cancellationToken);
            if (expense is null)
                throw new KeyNotFoundException("A despesa selecionada não foi encontrada para este usuário.");

            var sourceAmount = ObterValorParaCadastro(
                source.Amount,
                source.CurrencyCode,
                source.AmountInAccountCurrency,
                source.AccountCurrencyCode)!.Value;
            var sourceDate = DateOnly.FromDateTime(DataTransacaoBrasilia(source.Date));
            if (!DespesaCorrespondeAoSnapshot(
                    expense,
                    request.ExpectedDescription!,
                    request.ExpectedDate!.Value,
                    request.ExpectedAmount!.Value)
                || ObterMotivosCorrespondencia(
                    expense.Descricao,
                    DateOnly.FromDateTime(expense.Data),
                    expense.Valor,
                    source.Description,
                    sourceDate,
                    sourceAmount) is null)
            {
                throw new PluggyExpenseReconciliationConflictException(
                    "candidate_changed",
                    "A despesa mudou desde a comparação. Atualize a lista e revise novamente.");
            }

            var targetAlreadyLinked = await _dbContext.PluggyTransactionImports
                .AsNoTracking()
                .AnyAsync(
                    item => item.UsuarioId == usuarioId
                        && item.RecordType == "expense"
                        && item.RecordId == expense.Id,
                    cancellationToken);
            if (targetAlreadyLinked)
                throw new PluggyExpenseReconciliationConflictException(
                    "target_already_linked",
                    "Esta despesa já representa outra transação Open Finance.");

            if (request.Action == "replace")
            {
                var hasRefund = await _dbContext.Receitas
                    .AsNoTracking()
                    .AnyAsync(revenue => revenue.UsuarioId == usuarioId
                        && revenue.Natureza == NaturezaReceita.Reembolso
                        && revenue.DespesaVinculadaId == expense.Id,
                        cancellationToken);
                if (expense.ParcelamentoId.HasValue || hasRefund)
                    throw new PluggyTransactionNotImportableException(
                        expense.ParcelamentoId.HasValue
                            ? "Despesas parceladas não podem ser substituídas por uma única transação."
                            : "Despesas com reembolso não podem ser substituídas por uma única transação.");

                expense.AtualizarDescricao(request.Description!.Trim());
                expense.AtualizarValor(decimal.Round(request.Amount!.Value, 2, MidpointRounding.AwayFromZero));
                expense.AtualizarData(request.Date!.Value.ToDateTime(TimeOnly.MinValue));
                await _despesaService.AtualizarAsync(expense);
            }

            var registeredAt = DateTimeOffset.UtcNow;
            _dbContext.PluggyTransactionImports.Add(new PluggyTransactionImport(
                usuarioId,
                source.TransactionId,
                source.ConnectionId,
                "expense",
                expense.Id,
                registeredAt));
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transactionScope.CommitAsync(cancellationToken);

            return new PluggyExpenseReconciliationResultDTO
            {
                TransactionId = source.TransactionId,
                Action = request.Action,
                RecordType = "expense",
                RecordId = expense.Id,
                RegisteredAt = registeredAt
            };
        }
        catch (DbUpdateException)
        {
            await transactionScope.RollbackAsync(cancellationToken);
            _dbContext.ChangeTracker.Clear();
            var concurrentSource = await _dbContext.PluggyTransactionImports
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.UsuarioId == usuarioId && item.TransactionId == source.TransactionId,
                    cancellationToken);
            if (concurrentSource is not null)
                throw new PluggyTransactionAlreadyRegisteredException(concurrentSource);

            var concurrentTarget = await _dbContext.PluggyTransactionImports
                .AsNoTracking()
                .AnyAsync(item => item.UsuarioId == usuarioId
                    && item.RecordType == "expense"
                    && item.RecordId == request.TargetExpenseId.Value,
                    cancellationToken);
            if (concurrentTarget)
                throw new PluggyExpenseReconciliationConflictException(
                    "target_already_linked",
                    "Esta despesa já representa outra transação Open Finance.");
            throw;
        }
        catch
        {
            await transactionScope.RollbackAsync(cancellationToken);
            _dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    private static void ValidarCamposRevisados(
        PluggyExpenseReconciliationRequestDTO request,
        bool requireClassification)
    {
        if (string.IsNullOrWhiteSpace(request.Description))
            throw new ArgumentException("A descrição da despesa é obrigatória.");
        if (!request.Amount.HasValue || request.Amount.Value <= 0)
            throw new ArgumentException("O valor da despesa deve ser maior que zero.");
        if (!request.Date.HasValue || request.Date.Value == default)
            throw new ArgumentException("A data da despesa é obrigatória.");
        if (requireClassification)
        {
            if (!request.IdContaFinanceira.HasValue || request.IdContaFinanceira.Value == Guid.Empty)
                throw new ArgumentException("Selecione a conta financeira da despesa.");
            ValidarSelecaoCategoria(
                request.IdCategoria,
                request.NewCategoryDescription,
                request.NewCategoryParentId);
        }
    }

    public async Task<PluggyInvestmentReconciliationResultDTO> ReconciliarInvestimentoAsync(
        string usuarioId,
        PluggyInvestmentReconciliationRequestDTO request,
        CancellationToken cancellationToken = default,
        Guid? carteiraId = null)
    {
        var walletId = await ObterCarteiraIdAsync(usuarioId, carteiraId, cancellationToken);
        if (request is null || string.IsNullOrWhiteSpace(request.TransactionId))
            throw new ArgumentException("A transação de origem é obrigatória.");
        if (request.Action is not ("create" or "link" or "replace"))
            throw new ArgumentException("Escolha uma ação válida para o investimento.");

        var contas = await ListarContasAsync(usuarioId, cancellationToken, walletId);
        var hoje = DateOnly.FromDateTime(DateTime.UtcNow.Date);
        var sources = contas.Count == 0
            ? Array.Empty<PluggyTransactionPreviewDTO>()
            : await ListarTransacoesParaContasAsync(
                usuarioId,
                walletId,
                contas,
                hoje.AddDays(-30),
                hoje,
                cancellationToken,
                "investment");
        var source = sources.SingleOrDefault(item => string.Equals(
            item.TransactionId,
            request.TransactionId,
            StringComparison.Ordinal));
        if (source is null)
            throw new KeyNotFoundException("A transação não foi encontrada nas conexões Meu Pluggy deste usuário.");

        var existingSource = await _dbContext.PluggyTransactionImports
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.UsuarioId == usuarioId && item.TransactionId == source.TransactionId,
                cancellationToken);
        if (existingSource is not null)
        {
            var mesmaAcao = request.Action is "link" or "replace"
                && request.TargetInvestmentId == existingSource.RecordId;
            var mesmaCriacao = false;
            if (request.Action == "create"
                && request.Investment is not null
                && request.Investment.OperacaoId != Guid.Empty
                && existingSource.RecordType == "investment")
            {
                try
                {
                    var investimentoExistente = await _investimentoService.GetInvestimentoByIdAsync(existingSource.RecordId);
                    mesmaCriacao = investimentoExistente.OperacaoId == request.Investment.OperacaoId;
                }
                catch (InvalidOperationException) { }
            }

            if (existingSource.RecordType == "investment" && (mesmaAcao || mesmaCriacao))
                return new PluggyInvestmentReconciliationResultDTO
                {
                    TransactionId = existingSource.TransactionId,
                    Action = request.Action,
                    RecordId = existingSource.RecordId,
                    RegisteredAt = existingSource.RegisteredAt
                };

            throw new PluggyTransactionAlreadyRegisteredException(existingSource);
        }

        if (!PodeReconciliarComoInvestimento(source, request.ReviewedClassification) || !source.Importable)
            throw new PluggyTransactionNotImportableException(
                source.ImportUnavailableReason ?? "Esta transação não foi classificada como investimento ou ainda não teve sua natureza confirmada.");

        if (request.Action == "create")
        {
            if (request.Investment is null)
                throw new ArgumentException("Revise e informe os dados necessários do ativo antes de salvar.");
            if (request.Investment.OperacaoId == Guid.Empty)
                throw new ArgumentException("Identificador da operação é obrigatório.");
            if (request.Investment.ValorAtual != decimal.Round(
                request.Investment.ValorAtual, 2, MidpointRounding.AwayFromZero))
                throw new ArgumentException("O valor atual deve ter no máximo duas casas decimais.");
            if (source.PossibleDuplicateCandidates.Count > 0 && !request.ConfirmPossibleDuplicate)
                throw new PluggyInvestmentReconciliationConflictException(
                    "duplicate_confirmation_required",
                    "Há um possível investimento correspondente. Revise a candidata ou confirme que deseja cadastrar outro.");
        }
        else
        {
            if (!request.TargetInvestmentId.HasValue || request.TargetInvestmentId.Value == Guid.Empty)
                throw new ArgumentException("Selecione o investimento que deseja manter ou substituir.");

            var candidate = source.PossibleDuplicateCandidates
                .SingleOrDefault(item => item.RecordId == request.TargetInvestmentId.Value
                    && item.RecordType == "investment");
            if (candidate is null || !candidate.CanLink)
                throw new PluggyInvestmentReconciliationConflictException(
                    "candidate_changed",
                    "A correspondência não está mais disponível. Atualize a lista e revise novamente.");
            if (string.IsNullOrWhiteSpace(request.ExpectedDescription)
                || !request.ExpectedDate.HasValue
                || !request.ExpectedAmount.HasValue
                || !CandidatoCorrespondeAoSnapshot(
                    candidate,
                    request.ExpectedDescription,
                    request.ExpectedDate.Value,
                    request.ExpectedAmount.Value))
                throw new PluggyInvestmentReconciliationConflictException(
                    "candidate_changed",
                    "O investimento mudou desde que foi exibido. Atualize a lista e revise novamente.");

            if (request.Action == "replace")
            {
                if (!candidate.CanReplace)
                    throw new PluggyTransactionNotImportableException(
                        candidate.CannotReplaceReason ?? "Este investimento não pode ser substituído com segurança.");
                if (string.IsNullOrWhiteSpace(request.Description)
                    || !request.Amount.HasValue
                    || request.Amount.Value <= 0
                    || request.Amount.Value != decimal.Round(request.Amount.Value, 2, MidpointRounding.AwayFromZero)
                    || !request.Date.HasValue)
                    throw new ArgumentException("Revise descrição, data e valor atual antes de substituir o investimento.");
            }
        }

        await using var transactionScope = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        try
        {
            var concurrentSource = await _dbContext.PluggyTransactionImports
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.UsuarioId == usuarioId && item.TransactionId == source.TransactionId,
                    cancellationToken);
            if (concurrentSource is not null)
                throw new PluggyTransactionAlreadyRegisteredException(concurrentSource);

            Guid investmentId;
            if (request.Action == "create")
            {
                var created = await _investimentoService.CriarInvestimentoAsync(request.Investment!);
                investmentId = created.Id;
            }
            else
            {
                Investimento investimento;
                try
                {
                    investimento = await _investimentoService.GetInvestimentoByIdAsync(request.TargetInvestmentId!.Value);
                }
                catch (InvalidOperationException)
                {
                    throw new KeyNotFoundException("Investimento não encontrado para este usuário.");
                }

                var candidato = source.PossibleDuplicateCandidates.SingleOrDefault(item =>
                    item.RecordId == investimento.Id && item.RecordType == "investment");
                if (candidato is null
                    || !CandidatoCorrespondeAoSnapshot(
                        candidato,
                        investimento.Descricao,
                        DateOnly.FromDateTime(investimento.DataInvestimento),
                        investimento.ValorAtual)
                    || !CandidatoCorrespondeAoSnapshot(
                        candidato,
                        request.ExpectedDescription!,
                        request.ExpectedDate!.Value,
                        request.ExpectedAmount!.Value))
                    throw new PluggyInvestmentReconciliationConflictException(
                        "candidate_changed",
                        "O investimento mudou durante a revisão. Atualize a lista e tente novamente.");

                if (request.Action == "replace")
                {
                    if (!investimento.Ativo)
                        throw new PluggyTransactionNotImportableException(
                            "Investimentos inativos podem ser vinculados, mas não substituídos.");
                    await _investimentoService.AtualizarDadosReconciliadosAsync(
                        investimento.Id,
                        request.Description!,
                        request.Date!.Value.ToDateTime(TimeOnly.MinValue),
                        request.Amount!.Value);
                }
                investmentId = investimento.Id;
            }

            var registeredAt = DateTimeOffset.UtcNow;
            _dbContext.PluggyTransactionImports.Add(new PluggyTransactionImport(
                usuarioId,
                source.TransactionId,
                source.ConnectionId,
                "investment",
                investmentId,
                registeredAt));
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transactionScope.CommitAsync(cancellationToken);

            return new PluggyInvestmentReconciliationResultDTO
            {
                TransactionId = source.TransactionId,
                Action = request.Action,
                RecordId = investmentId,
                RegisteredAt = registeredAt
            };
        }
        catch (DbUpdateException)
        {
            await transactionScope.RollbackAsync(cancellationToken);
            _dbContext.ChangeTracker.Clear();
            var concurrentSource = await _dbContext.PluggyTransactionImports
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.UsuarioId == usuarioId && item.TransactionId == source.TransactionId,
                    cancellationToken);
            if (concurrentSource is not null)
                throw new PluggyTransactionAlreadyRegisteredException(concurrentSource);
            throw;
        }
        catch
        {
            await transactionScope.RollbackAsync(cancellationToken);
            _dbContext.ChangeTracker.Clear();
            throw;
        }
    }

    private static bool CandidatoCorrespondeAoSnapshot(
        PluggyDuplicateCandidateDTO candidate,
        string description,
        DateOnly date,
        decimal amount) =>
        string.Equals(candidate.Description, description, StringComparison.Ordinal)
        && candidate.Date == date
        && decimal.Round(candidate.Amount, 2, MidpointRounding.AwayFromZero)
            == decimal.Round(amount, 2, MidpointRounding.AwayFromZero);

    private static bool DespesaCorrespondeAoSnapshot(
        Despesa expense,
        string description,
        DateOnly date,
        decimal amount) =>
        string.Equals(expense.Descricao, description, StringComparison.Ordinal)
        && DateOnly.FromDateTime(expense.Data) == date
        && decimal.Round(expense.Valor, 2, MidpointRounding.AwayFromZero)
            == decimal.Round(amount, 2, MidpointRounding.AwayFromZero);

    private static void ValidarSelecaoCategoria(Guid? idCategoria, string? descricaoNovaCategoria, Guid? categoriaPaiId)
    {
        var hasExistingCategory = idCategoria.HasValue;
        var hasNewCategory = descricaoNovaCategoria is not null || categoriaPaiId.HasValue;
        if (hasExistingCategory == hasNewCategory)
            throw new ArgumentException("Selecione uma categoria existente ou informe uma nova categoria e sua categoria-pai.");

        if (hasExistingCategory && idCategoria == Guid.Empty)
            throw new ArgumentException("Selecione uma categoria de despesa válida.");

        if (hasNewCategory
            && (string.IsNullOrWhiteSpace(descricaoNovaCategoria)
                || descricaoNovaCategoria.Trim().Length > 100
                || !categoriaPaiId.HasValue
                || categoriaPaiId == Guid.Empty))
            throw new ArgumentException("Informe o nome da nova categoria e uma categoria-pai válida.");
    }

    private static bool PodeReconciliarComoDespesa(PluggyTransactionPreviewDTO source)
        => PodeReconciliarComoDespesa(source, null);

    private static bool PodeReconciliarComoDespesa(
        PluggyTransactionPreviewDTO source,
        string? reviewedClassification)
    {
        if (!string.Equals(source.Direction, "DEBIT", StringComparison.OrdinalIgnoreCase))
            return false;

        var posted = string.Equals(source.Status, "POSTED", StringComparison.OrdinalIgnoreCase);
        var pending = string.Equals(source.Status, "PENDING", StringComparison.OrdinalIgnoreCase);
        var confirmedExpense = string.Equals(reviewedClassification, "expense", StringComparison.OrdinalIgnoreCase);
        if (posted && string.Equals(source.Classification, "EXPENSE", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrWhiteSpace(reviewedClassification) || confirmedExpense;

        return (posted || pending)
            && string.Equals(source.Classification, "REVIEW", StringComparison.OrdinalIgnoreCase)
            && confirmedExpense;
    }

    private static bool PodeReconciliarComoReceita(
        PluggyTransactionPreviewDTO source,
        string? reviewedClassification)
    {
        if (!string.Equals(source.Direction, "CREDIT", StringComparison.OrdinalIgnoreCase))
            return false;

        var confirmedRevenue = string.Equals(reviewedClassification, "revenue", StringComparison.OrdinalIgnoreCase);
        if (string.Equals(source.Classification, "REVENUE", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrWhiteSpace(reviewedClassification) || confirmedRevenue;

        return string.Equals(source.Classification, "REVIEW", StringComparison.OrdinalIgnoreCase)
            && confirmedRevenue;
    }

    private static bool PodeReconciliarComoInvestimento(PluggyTransactionPreviewDTO source)
        => PodeReconciliarComoInvestimento(source, null);

    private static bool PodeReconciliarComoInvestimento(
        PluggyTransactionPreviewDTO source,
        string? reviewedClassification)
    {
        var destinoConfirmado =
            string.Equals(source.Classification, "INVESTMENT", StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrWhiteSpace(reviewedClassification)
            || string.Equals(source.Classification, "REVIEW", StringComparison.OrdinalIgnoreCase)
                && string.Equals(reviewedClassification, "investment", StringComparison.OrdinalIgnoreCase);
        if (!destinoConfirmado
            || !string.Equals(source.Direction, "DEBIT", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(source.Status, "POSTED", StringComparison.OrdinalIgnoreCase))
            return false;
        var value = ObterValorParaCadastro(
            source.Amount,
            source.CurrencyCode,
            source.AmountInAccountCurrency,
            source.AccountCurrencyCode);
        return value.HasValue
            && value.Value > 0
            && value.Value == decimal.Round(value.Value, 2, MidpointRounding.AwayFromZero);
    }

    private static string? TextoMetadado(JsonElement? value)
    {
        if (!value.HasValue)
            return null;

        var item = value.Value;
        return item.ValueKind switch
        {
            JsonValueKind.String => item.GetString(),
            JsonValueKind.Number => item.GetRawText(),
            JsonValueKind.Object => string.Join(" ", item.EnumerateObject()
                .Select(property => TextoMetadado(property.Value))
                .Where(text => !string.IsNullOrWhiteSpace(text))),
            JsonValueKind.Array => string.Join(" ", item.EnumerateArray()
                .Select(child => TextoMetadado(child))
                .Where(text => !string.IsNullOrWhiteSpace(text))),
            _ => null
        };
    }

    public async Task RemoverConexaoAsync(
        string usuarioId,
        Guid connectionId,
        CancellationToken cancellationToken = default,
        Guid? carteiraId = null)
    {
        var walletId = await ObterCarteiraIdAsync(usuarioId, carteiraId, cancellationToken);
        var connection = await _dbContext.PluggyConnections
            .SingleOrDefaultAsync(
                entry => entry.Id == connectionId && entry.UsuarioId == usuarioId && entry.CarteiraId == walletId,
                cancellationToken);
        if (connection is null)
            throw new KeyNotFoundException("Conexão bancária não encontrada.");

        _dbContext.PluggyConnections.Remove(connection);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task AnexarSituacaoCadastroAsync(
        string usuarioId,
        Guid carteiraId,
        IReadOnlyCollection<PluggyTransactionPreviewDTO> transactions,
        CancellationToken cancellationToken,
        string? targetType)
    {
        if (transactions.Count == 0)
            return;

        var sourceIds = transactions.Select(transaction => transaction.TransactionId).ToArray();
        var connectionIds = transactions.Select(transaction => transaction.ConnectionId).Distinct().ToArray();
        var registered = await _dbContext.PluggyTransactionImports
            .AsNoTracking()
            .Where(item => item.UsuarioId == usuarioId && sourceIds.Contains(item.TransactionId) && connectionIds.Contains(item.ConnectionId))
            .ToDictionaryAsync(item => item.TransactionId, cancellationToken);

        var earliest = transactions.Min(transaction => DataTransacaoBrasilia(transaction.Date));
        var latest = transactions.Max(transaction => DataTransacaoBrasilia(transaction.Date));
        var expenses = await _dbContext.Despesas
            .AsNoTracking()
            .Where(expense => expense.UsuarioId == usuarioId
                && expense.ContaFinanceira.CarteiraId == carteiraId
                && expense.Data >= earliest.AddDays(-1)
                && expense.Data <= latest.AddDays(1))
            .Select(expense => new PluggyDuplicateCandidateDTO
            {
                RecordType = "expense",
                RecordId = expense.Id,
                Description = expense.Descricao,
                Date = DateOnly.FromDateTime(expense.Data),
                Amount = expense.Valor,
                AccountName = expense.ContaFinanceira.Descricao,
                CategoryName = expense.Categoria.Descricao,
                CanReplace = !expense.ParcelamentoId.HasValue,
                CannotReplaceReason = expense.ParcelamentoId.HasValue
                    ? "Despesas parceladas não podem ser substituídas por uma única transação."
                    : null
            })
            .ToListAsync(cancellationToken);
        var expenseIds = expenses.Select(expense => expense.RecordId).ToArray();
        var linkedExpenseIds = expenseIds.Length == 0
            ? new HashSet<Guid>()
            : (await _dbContext.PluggyTransactionImports
                    .AsNoTracking()
                    .Where(item => item.UsuarioId == usuarioId
                        && item.RecordType == "expense"
                        && expenseIds.Contains(item.RecordId))
                    .Select(item => item.RecordId)
                    .Distinct()
                    .ToListAsync(cancellationToken))
                .ToHashSet();
        var reimbursedExpenseIds = expenseIds.Length == 0
            ? new HashSet<Guid>()
            : (await _dbContext.Receitas
                    .AsNoTracking()
                    .Where(revenue => revenue.UsuarioId == usuarioId
                        && revenue.Natureza == NaturezaReceita.Reembolso
                        && revenue.DespesaVinculadaId.HasValue
                        && expenseIds.Contains(revenue.DespesaVinculadaId.Value))
                    .Select(revenue => revenue.DespesaVinculadaId!.Value)
                    .Distinct()
                    .ToListAsync(cancellationToken))
                .ToHashSet();
        foreach (var expense in expenses)
        {
            if (linkedExpenseIds.Contains(expense.RecordId))
            {
                expense.CanLink = false;
                expense.CanReplace = false;
                expense.CannotReplaceReason = "Esta despesa já está vinculada a outra transação Open Finance.";
            }
            else if (reimbursedExpenseIds.Contains(expense.RecordId))
            {
                expense.CanReplace = false;
                expense.CannotReplaceReason = "Despesas com reembolso não podem ser substituídas por uma única transação.";
            }
        }
        var revenues = await _dbContext.Receitas
            .AsNoTracking()
            .Where(revenue => revenue.UsuarioId == usuarioId
                && revenue.ContaFinanceira.CarteiraId == carteiraId
                && revenue.Data >= earliest.AddDays(-1)
                && revenue.Data <= latest.AddDays(1))
            .Select(revenue => new PluggyDuplicateCandidateDTO
            {
                RecordType = "revenue",
                RecordId = revenue.Id,
                Description = revenue.Descricao,
                Date = DateOnly.FromDateTime(revenue.Data),
                Amount = revenue.Valor
            })
            .ToListAsync(cancellationToken);
        var investments = string.Equals(targetType, "investment", StringComparison.OrdinalIgnoreCase)
            ? await _dbContext.Investimentos
                .AsNoTracking()
                .Where(investment => investment.UsuarioId == usuarioId
                    && investment.DataInvestimento >= earliest.AddDays(-1)
                    && investment.DataInvestimento <= latest.AddDays(1))
                .Select(investment => new PluggyDuplicateCandidateDTO
                {
                    RecordType = "investment",
                    RecordId = investment.Id,
                    Name = investment.Nome,
                    Description = investment.Descricao,
                    Date = DateOnly.FromDateTime(investment.DataInvestimento),
                    Amount = investment.ValorAtual,
                    Quantity = investment.Quantidade,
                    AveragePrice = investment.PrecoMedio,
                    GroupName = investment.GrupoObjetivoInvestimento == null ? null : investment.GrupoObjetivoInvestimento.Nome,
                    AssetType = investment.TipoAtivo == null ? null : investment.TipoAtivo.ToString(),
                    CanLink = true,
                    CanReplace = investment.Ativo,
                    CannotReplaceReason = investment.Ativo
                        ? null
                        : "Investimentos inativos podem ser vinculados, mas não substituídos."
                })
                .ToListAsync(cancellationToken)
            : new List<PluggyDuplicateCandidateDTO>();

        foreach (var source in transactions)
        {
            if (registered.TryGetValue(source.TransactionId, out var link))
            {
                source.RegistrationStatus = "REGISTERED";
                source.RegisteredRecordType = link.RecordType;
                source.RegisteredRecordId = link.RecordId;
                source.Importable = false;
                source.ImportUnavailableReason = "Esta transação já está cadastrada no YourMoney.";
                continue;
            }

            var expectedRecordType = string.Equals(targetType, "investment", StringComparison.OrdinalIgnoreCase)
                ? "investment"
                : source.Direction switch
                {
                    "DEBIT" => "expense",
                    "CREDIT" => "revenue",
                    _ => null
                };
            var amount = ObterValorParaCadastro(
                source.Amount,
                source.CurrencyCode,
                source.AmountInAccountCurrency,
                source.AccountCurrencyCode);
            if (expectedRecordType is null)
                continue;
            if (expectedRecordType == "investment"
                && source.Classification is not ("INVESTMENT" or "REVIEW"))
            {
                source.Importable = false;
                source.ImportUnavailableReason = "Esta transação não foi classificada como aquisição de investimento.";
                continue;
            }
            if (!amount.HasValue)
            {
                source.Importable = false;
                source.ImportUnavailableReason ??= "Esta transação não possui um valor BRL confiável.";
                continue;
            }

            var sourceDate = DateOnly.FromDateTime(DataTransacaoBrasilia(source.Date));
            var candidates = expectedRecordType switch
            {
                "expense" => expenses,
                "revenue" => revenues,
                _ => investments
            };
            var matchingCandidates = candidates
                .Select(item => (Candidate: item, Reasons: expectedRecordType == "revenue"
                    ? ObterMotivosCorrespondenciaExata(
                        item.Description, item.Date, item.Amount, source.Description, sourceDate, amount.Value)
                    : ObterMotivosCorrespondencia(
                        item.Description, item.Date, item.Amount, source.Description, sourceDate, amount.Value)))
                .Where(match => match.Reasons is not null)
                .ToArray();

            if (matchingCandidates.Length > 0)
            {
                foreach (var (candidate, reasons) in matchingCandidates)
                {
                    candidate.Reason = string.Join("; ", reasons!);
                    candidate.MatchReasons = reasons!;
                }
                source.PossibleDuplicate = true;
                source.DuplicateCandidate = matchingCandidates[0].Candidate;
                if (expectedRecordType is "expense" or "investment")
                    source.PossibleDuplicateCandidates = matchingCandidates
                        .Select(match => match.Candidate)
                        .ToArray();
            }
        }
    }

    private static IReadOnlyList<string>? ObterMotivosCorrespondencia(
        string? registeredDescription,
        DateOnly registeredDate,
        decimal registeredAmount,
        string? sourceDescription,
        DateOnly sourceDate,
        decimal sourceAmount)
    {
        var diasEntreLancamentos = Math.Abs(registeredDate.DayNumber - sourceDate.DayNumber);
        if (diasEntreLancamentos > 1)
            return null;

        var mesmoValor = decimal.Round(registeredAmount, 2, MidpointRounding.AwayFromZero)
            == decimal.Round(sourceAmount, 2, MidpointRounding.AwayFromZero);
        var mesmaDescricao = NormalizarDescricao(registeredDescription)
            == NormalizarDescricao(sourceDescription);
        if (!mesmoValor && !(mesmaDescricao && diasEntreLancamentos == 0))
            return null;

        return new[]
        {
            diasEntreLancamentos == 0 ? "Mesma data" : "Data com diferença de um dia",
            mesmoValor ? "Mesmo valor em centavos" : "Valor diferente",
            mesmaDescricao ? "Descrição igual após normalização" : "Descrição diferente"
        };
    }

    private static IReadOnlyList<string>? ObterMotivosCorrespondenciaExata(
        string? registeredDescription,
        DateOnly registeredDate,
        decimal registeredAmount,
        string? sourceDescription,
        DateOnly sourceDate,
        decimal sourceAmount)
    {
        if (registeredDate != sourceDate
            || decimal.Round(registeredAmount, 2, MidpointRounding.AwayFromZero)
                != decimal.Round(sourceAmount, 2, MidpointRounding.AwayFromZero)
            || NormalizarDescricao(registeredDescription) != NormalizarDescricao(sourceDescription))
            return null;

        return new[]
        {
            "Mesmo tipo de lançamento",
            "Mesmo valor em centavos",
            "Mesma data",
            "Descrição igual após normalização"
        };
    }

    private static decimal? ObterValorParaCadastro(
        decimal amount,
        string? transactionCurrency,
        decimal? amountInAccountCurrency,
        string? accountCurrency)
    {
        var accountCode = NormalizarMoeda(accountCurrency);
        var transactionCode = NormalizarMoeda(transactionCurrency);
        if (accountCode != "BRL")
            return null;
        if (transactionCode == "BRL")
            return Math.Abs(amount);
        if (amountInAccountCurrency.HasValue)
            return Math.Abs(amountInAccountCurrency.Value);
        return null;
    }

    private static DateTime DataTransacaoBrasilia(DateTimeOffset date) =>
        date.ToOffset(TimeSpan.FromHours(-3)).Date;

    private static string NormalizarDescricao(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return string.Empty;

        var normalized = description.Normalize(NormalizationForm.FormD);
        var chars = normalized
            .Where(character => CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray();
        return new string(chars);
    }

    private static PluggyExpenseCategoryMapping? ObterCategoriaMapeada(
        PluggyTransaction transaction,
        IReadOnlyDictionary<string, PluggyExpenseCategoryMapping> mappings)
    {
        var categoryId = TextoMetadado(transaction.CategoryId);
        return string.IsNullOrWhiteSpace(categoryId) ? null : mappings.GetValueOrDefault(categoryId);
    }

    private static bool CategoriaExigeConfirmacao(
        PluggyTransaction transaction,
        IReadOnlyDictionary<string, PluggyExpenseCategoryMapping> mappings)
    {
        var mapping = ObterCategoriaMapeada(transaction, mappings);
        if (mapping is not null)
            return mapping.RequiresConfirmation || !mapping.IdCategoria.HasValue;

        return string.Equals(
            NormalizarDescricao(transaction.Category),
            "fooddelivery",
            StringComparison.Ordinal);
    }

    private static string NormalizarMoeda(string? currencyCode) =>
        string.IsNullOrWhiteSpace(currencyCode) ? "UNKNOWN" : currencyCode.Trim().ToUpperInvariant();

    private static string NormalizarTipoConta(string? accountType) =>
        string.Equals(accountType, "CREDIT", StringComparison.OrdinalIgnoreCase)
            ? "CREDIT"
            : string.Equals(accountType, "BANK", StringComparison.OrdinalIgnoreCase)
                ? "BANK"
                : string.IsNullOrWhiteSpace(accountType) ? "UNKNOWN" : accountType.Trim().ToUpperInvariant();

    private static string NormalizarDirecao(string? direction) =>
        string.Equals(direction, "CREDIT", StringComparison.OrdinalIgnoreCase)
            ? "CREDIT"
            : string.Equals(direction, "DEBIT", StringComparison.OrdinalIgnoreCase)
                ? "DEBIT"
                : "UNKNOWN";

    private async Task<List<PluggyConnection>> ListarConexoesDoUsuarioAsync(
        string usuarioId,
        Guid carteiraId,
        CancellationToken cancellationToken) => await _dbContext.PluggyConnections
            .Where(connection => connection.UsuarioId == usuarioId && connection.CarteiraId == carteiraId)
            .OrderBy(connection => connection.ConnectedAt)
            .ToListAsync(cancellationToken);

    private async Task<List<PluggyConnection>> AtualizarMetadadosConexoesAsync(
        string usuarioId,
        Guid carteiraId,
        CancellationToken cancellationToken)
    {
        var connections = await ListarConexoesDoUsuarioAsync(usuarioId, carteiraId, cancellationToken);
        if (connections.Count == 0)
            return connections;

        var apiKey = await ObterApiKeyAsync(usuarioId, carteiraId, cancellationToken);
        foreach (var connection in connections)
        {
            var itemId = Guid.Parse(connection.PluggyItemId);
            var item = await ObterItemAsync(apiKey, itemId, cancellationToken);
            ValidarItemPessoal(usuarioId, carteiraId, item);
            var status = string.Equals(item.Error?.Code, "USER_AUTHORIZATION_EXPIRED", StringComparison.Ordinal)
                ? item.Error.Code
                : item.Status;
            connection.Atualizar(
                item.Id,
                connection.InstitutionName,
                MeuPluggyConnectorId,
                status,
                item.IsSandbox,
                item.LastUpdatedAt,
                item.ConsentExpiresAt);
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        return connections;
    }

    private static void GarantirAutorizacoesAtivas(IEnumerable<PluggyConnection> connections)
    {
        var now = DateTimeOffset.UtcNow;
        var currentConnections = connections.ToArray();
        if (currentConnections.Any(connection =>
                (connection.ConsentExpiresAt.HasValue && connection.ConsentExpiresAt.Value <= now)
                || string.Equals(connection.Status, "USER_AUTHORIZATION_EXPIRED", StringComparison.Ordinal)))
            throw new PluggyConsentExpiredException();

        if (currentConnections.Any(connection =>
                !string.Equals(connection.Status, "UPDATED", StringComparison.OrdinalIgnoreCase)))
            throw new PluggyIntegrationException("O Meu Pluggy ainda não disponibilizou dados atualizados para uma das conexões.");
    }

    private async Task<PluggyItem> ObterItemAsync(
        string apiKey,
        Guid itemId,
        CancellationToken cancellationToken) => await ObterAsync<PluggyItem>(
            $"items/{itemId:D}",
            apiKey,
            "Não foi possível validar a conexão com a instituição.",
            cancellationToken);

    private async Task<T> ObterAsync<T>(
        string path,
        string apiKey,
        string publicError,
        CancellationToken cancellationToken)
    {
        using var response = await EnviarAsync(HttpMethod.Get, path, apiKey, null, cancellationToken);
        GarantirSucesso(response, publicError);
        var value = await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken);
        return value ?? throw new PluggyIntegrationException("A Pluggy retornou uma resposta inválida.");
    }

    private async Task<HttpResponseMessage> EnviarAsync(
        HttpMethod method,
        string path,
        string apiKey,
        object? body,
        CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient("Pluggy");
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-API-KEY", apiKey);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await client.SendAsync(request, cancellationToken);
    }

    private void GarantirSucesso(
        HttpResponseMessage response,
        string publicError)
    {
        if (response.IsSuccessStatusCode)
            return;

        _logger.LogWarning("A Pluggy respondeu com status {StatusCode}.", (int)response.StatusCode);
        throw new PluggyIntegrationException(publicError);
    }

    private async Task<string> ObterApiKeyAsync(string usuarioId, Guid carteiraId, CancellationToken cancellationToken)
    {
        string? clientId;
        string? clientSecret;
        var storedCredential = await _dbContext.PluggyCredentials
            .AsNoTracking()
            .SingleOrDefaultAsync(credential => credential.UsuarioId == usuarioId && credential.CarteiraId == carteiraId, cancellationToken);
        if (storedCredential is not null)
        {
            clientId = storedCredential.ClientId;
            try
            {
                clientSecret = DesprotegerSegredo(storedCredential, carteiraId);
            }
            catch (System.Security.Cryptography.CryptographicException exception)
            {
                _logger.LogWarning(exception, "Não foi possível abrir o segredo Pluggy salvo com o provedor de proteção atual.");
                throw new PluggyConfigurationException(MensagemCredenciaisProtegidasIndisponiveis);
            }
        }
        else
        {
            var serverCredentials = ObterCredenciaisDoServidor();
            if (serverCredentials.HasAnyValue && !serverCredentials.IsComplete)
                throw new PluggyConfigurationException("A configuração de credenciais Pluggy no servidor está incompleta.");
            if (!serverCredentials.HasAnyValue)
                throw new PluggyConfigurationException();

            // Environment credentials remain a compatibility path for the configured original holder only.
            await ValidarTitularPessoalAsync(usuarioId, carteiraId, cancellationToken);
            clientId = serverCredentials.ClientId;
            clientSecret = serverCredentials.ClientSecret;
        }

        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            throw new PluggyConfigurationException();
        var cacheKey = CriarChaveCacheApi(carteiraId, clientId);
        if (_cache.TryGetValue<string>(cacheKey, out var cachedApiKey)
            && !string.IsNullOrWhiteSpace(cachedApiKey))
            return cachedApiKey;

        await AuthenticationLock.WaitAsync(cancellationToken);
        try
        {
            if (_cache.TryGetValue<string>(cacheKey, out cachedApiKey)
                && !string.IsNullOrWhiteSpace(cachedApiKey))
                return cachedApiKey;

            var apiKey = await AutenticarAplicacaoAsync(clientId, clientSecret, cancellationToken);
            _cache.Set(cacheKey, apiKey, ApiKeyCacheDuration);
            return apiKey;
        }
        finally
        {
            AuthenticationLock.Release();
        }
    }

    private const string MensagemCredenciaisProtegidasIndisponiveis =
        "As credenciais Pluggy salvas não podem ser abertas pelo servidor atual. Informe novamente o Client ID e o Client Secret nesta tela para atualizá-las.";

    private async Task<string> AutenticarAplicacaoAsync(
        string clientId,
        string clientSecret,
        CancellationToken cancellationToken,
        bool validarCredenciaisInformadas = false)
    {
        var client = _httpClientFactory.CreateClient("Pluggy");
        using var response = await client.PostAsJsonAsync(
            "auth",
            new { clientId, clientSecret },
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("A Pluggy respondeu à autenticação da aplicação com status {StatusCode}.", (int)response.StatusCode);
            if (validarCredenciaisInformadas
                && (response.StatusCode == System.Net.HttpStatusCode.Unauthorized
                    || response.StatusCode == System.Net.HttpStatusCode.Forbidden))
                throw new PluggyCredentialsInvalidException();
            throw new PluggyIntegrationException("Não foi possível autenticar a integração bancária.");
        }

        var body = await response.Content.ReadFromJsonAsync<AuthResponse>(cancellationToken: cancellationToken);
        if (string.IsNullOrWhiteSpace(body?.ApiKey))
            throw new PluggyIntegrationException("A Pluggy retornou uma autenticação inválida.");
        return body.ApiKey;
    }

    private async Task<string> ValidarCredenciaisInformadasAsync(
        string clientId,
        string clientSecret,
        CancellationToken cancellationToken) =>
        await AutenticarAplicacaoAsync(clientId, clientSecret, cancellationToken, validarCredenciaisInformadas: true);

    private object CriarConnectTokenPayload(string clientUserId)
    {
        // Cada banco Meu Pluggy vira um item independente, embora reutilize o login Meu Pluggy.
        // avoidDuplicates bloquearia a criação do segundo banco como se fosse credencial repetida.
        var options = new Dictionary<string, object>
        {
            ["clientUserId"] = clientUserId
        };

        var redirectUri = LerConfiguracao("PLUGGY_OAUTH_REDIRECT_URI", "Pluggy:OAuthRedirectUri");
        if (!string.IsNullOrWhiteSpace(redirectUri))
            options["oauthRedirectUri"] = redirectUri;

        var webhookUrl = LerConfiguracao("PLUGGY_WEBHOOK_URL", "Pluggy:WebhookUrl");
        if (!string.IsNullOrWhiteSpace(webhookUrl))
            options["webhookUrl"] = webhookUrl;

        return new Dictionary<string, object> { ["options"] = options };
    }

    private async Task ValidarTitularPessoalAsync(string usuarioId, Guid carteiraId, CancellationToken cancellationToken)
    {
        var isPrincipalWallet = await _dbContext.Carteiras
            .AsNoTracking()
            .AnyAsync(wallet => wallet.Id == carteiraId && wallet.UsuarioId == usuarioId && wallet.Principal, cancellationToken);
        if (!isPrincipalWallet)
            throw new PluggyConfigurationException("Configure credenciais Pluggy próprias nesta carteira.");

        var titularId = LerConfiguracao("PLUGGY_PERSONAL_OWNER_USER_ID", "Pluggy:PersonalOwnerUserId");
        if (string.IsNullOrWhiteSpace(titularId))
            throw new PluggyConfigurationException();
        if (!string.Equals(titularId.Trim(), usuarioId, StringComparison.Ordinal))
            throw new PluggyAuthorizationException();
    }

    private async Task<Guid> ObterCarteiraIdAsync(
        string usuarioId,
        Guid? carteiraId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(usuarioId))
            throw new ArgumentException("Usuário autenticado não identificado.", nameof(usuarioId));
        if (!carteiraId.HasValue)
            return (await _carteiraRepository.ObterOuCriarPrincipalAsync(usuarioId)).Id;
        if (carteiraId.Value == Guid.Empty
            || await _carteiraRepository.ObterAsync(carteiraId.Value, usuarioId) is not { } wallet)
            throw new KeyNotFoundException("Carteira não encontrada para este usuário.");
        return wallet.Id;
    }

    private string ProtegerSegredo(string clientSecret, Guid carteiraId) =>
        _dataProtectionProvider
            .CreateProtector("YourMoney.Pluggy.ClientSecret.v2", carteiraId.ToString("N"))
            .Protect(clientSecret);

    private string DesprotegerSegredo(PluggyCredential credential, Guid carteiraId)
    {
        try
        {
            return _dataProtectionProvider
                .CreateProtector("YourMoney.Pluggy.ClientSecret.v2", carteiraId.ToString("N"))
                .Unprotect(credential.ProtectedClientSecret);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            var principal = _dbContext.Carteiras.Local.FirstOrDefault(wallet => wallet.Id == carteiraId)?.Principal;
            if (principal != true)
            {
                // The caller's query is normally AsNoTracking; check persisted ownership before permitting legacy v1.
                principal = _dbContext.Carteiras.AsNoTracking()
                    .Where(wallet => wallet.Id == carteiraId)
                    .Select(wallet => (bool?)wallet.Principal)
                    .SingleOrDefault();
            }
            if (principal != true)
                throw;
            return _credentialProtector.Unprotect(credential.ProtectedClientSecret);
        }
    }

    private static string CriarChaveCacheApi(Guid carteiraId, string clientId) =>
        $"{ApiKeyCacheKey}:{carteiraId:N}:{clientId.Trim()}";

    private PluggyCredentialSource ObterCredenciaisDoServidor() => new(
        LerConfiguracao("PLUGGY_CLIENT_ID", "Pluggy:ClientId"),
        LerConfiguracao("PLUGGY_CLIENT_SECRET", "Pluggy:ClientSecret"));

    private static string? CriarDicaClientId(string? clientId)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            return null;
        var normalized = clientId.Trim();
        if (normalized.Length <= 8)
            return new string('•', normalized.Length);
        return $"{normalized[..4]}…{normalized[^4..]}";
    }

    private void ValidarItemPessoal(string usuarioId, Guid carteiraId, PluggyItem item)
    {
        var isWalletOwner = string.Equals(item.ClientUserId, carteiraId.ToString("D"), StringComparison.OrdinalIgnoreCase);
        var isLegacyPrincipalItem = !isWalletOwner
            && string.Equals(item.ClientUserId, usuarioId, StringComparison.Ordinal)
            && _dbContext.Carteiras.Any(wallet => wallet.Id == carteiraId && wallet.UsuarioId == usuarioId && wallet.Principal);
        if (!isWalletOwner && !isLegacyPrincipalItem)
            throw new PluggyIntegrationException("A Pluggy não conseguiu validar uma conexão pessoal armazenada.");
        if (item.Connector?.Id != MeuPluggyConnectorId || item.IsSandbox)
            throw new PluggyIntegrationException("A conexão cadastrada não é um item pessoal válido do Meu Pluggy.");
    }

    private static string? MascararNumeroConta(string? number)
    {
        if (string.IsNullOrWhiteSpace(number))
            return null;

        var digits = new string(number.Where(char.IsDigit).ToArray());
        if (digits.Length == 0)
            return null;
        return digits.Length <= 4 ? digits : digits[^4..];
    }

    private string LerConfiguracao(string environmentName, string configurationKey)
    {
        var environmentValue = Environment.GetEnvironmentVariable(environmentName);
        return string.IsNullOrWhiteSpace(environmentValue) ? _configuration[configurationKey] : environmentValue;
    }

    private static PluggyConnectionDTO MapearConexao(PluggyConnection connection) => new()
    {
        Id = connection.Id,
        InstitutionName = connection.InstitutionName,
        Status = connection.Status,
        IsSandbox = connection.IsSandbox,
        LastUpdatedAt = connection.LastUpdatedAt,
        ConsentExpiresAt = connection.ConsentExpiresAt,
        ConnectedAt = connection.ConnectedAt
    };

    private sealed class AuthResponse
    {
        public string ApiKey { get; set; } = string.Empty;
    }

    private readonly record struct PluggyCredentialSource(string? ClientId, string? ClientSecret)
    {
        public bool HasAnyValue => !string.IsNullOrWhiteSpace(ClientId) || !string.IsNullOrWhiteSpace(ClientSecret);
        public bool IsComplete => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
    }

    private sealed class ConnectTokenResponse
    {
        public string AccessToken { get; set; } = string.Empty;
    }

    private sealed class PluggyPage<T>
    {
        public List<T> Results { get; set; } = [];
        public int Page { get; set; }
        public int Total { get; set; }
        public int TotalPages { get; set; }
    }

    private sealed class PluggyProviderCategoryResponse
    {
        public string Id { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string? DescriptionTranslated { get; set; }
        public string? ParentId { get; set; }
        public string? ParentDescription { get; set; }
    }

    private sealed class PluggyCursorPage<T>
    {
        public List<T> Results { get; set; } = [];
        public string? Next { get; set; }
    }

    private sealed class PluggyItem
    {
        public string Id { get; set; } = string.Empty;
        public int? ConnectorId { get; set; }
        public PluggyConnector? Connector { get; set; }
        public string ClientUserId { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public bool IsSandbox { get; set; }
        public List<string> Products { get; set; } = [];
        public DateTimeOffset? LastUpdatedAt { get; set; }
        public DateTimeOffset? ConsentExpiresAt { get; set; }
        public PluggyItemError? Error { get; set; }
    }

    private sealed class PluggyItemError
    {
        public string Code { get; set; } = string.Empty;
    }

    private sealed class PluggyConnector
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    private sealed class PluggyAccount
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? MarketingName { get; set; }
        public string Type { get; set; } = string.Empty;
        public string? Number { get; set; }
        public decimal? Balance { get; set; }
        public string? CurrencyCode { get; set; }
    }

    private sealed class PluggyMerchant
    {
        public PluggyMerchant() { }
        public JsonElement? Name { get; set; }
        public JsonElement? Category { get; set; }
    }

    private sealed class PluggyPaymentData
    {
        public PluggyPaymentData() { }
        public JsonElement? Method { get; set; }
        public JsonElement? Reason { get; set; }
        public JsonElement? Receiver { get; set; }
    }

    private sealed class PluggyCreditCardMetadata
    {
        public PluggyCreditCardMetadata() { }
        public JsonElement? BillId { get; set; }
    }

    private sealed class PluggyTransaction
    {
        public string Id { get; set; } = string.Empty;
        public DateTimeOffset Date { get; set; }
        public string Description { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string? CurrencyCode { get; set; }
        public decimal? AmountInAccountCurrency { get; set; }
        public string? Type { get; set; }
        public string? OperationType { get; set; }
        public string? OperationTypeAdditionalInfo { get; set; }
        public string? Category { get; set; }
        public JsonElement? CategoryId { get; set; }
        public PluggyMerchant? Merchant { get; set; }
        public PluggyPaymentData? PaymentData { get; set; }
        public PluggyCreditCardMetadata? CreditCardMetadata { get; set; }
        public string Status { get; set; } = string.Empty;
    }
}
