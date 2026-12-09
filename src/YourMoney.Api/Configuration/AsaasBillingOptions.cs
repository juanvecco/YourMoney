#nullable enable

namespace YourMoney.Api.Configuration;

public sealed class AsaasBillingOptions
{
    public const string SectionName = "Billing";

    public bool Enabled { get; set; }
    public decimal? MonthlyValue { get; set; }
    public string? Description { get; set; }
    public int? FirstChargeOffsetDays { get; set; }
    public int CheckoutMinutesToExpire { get; set; } = 60;
    public string? PublicAppUrl { get; set; }
    public string? AsaasApiBaseUrl { get; set; }
    public string? AsaasCheckoutUrlPrefix { get; set; }
    public string? AsaasApiKey { get; set; }
    public string? AsaasWebhookToken { get; set; }

    public bool IsAvailable()
    {
        if (!Enabled || MonthlyValue is not > 0 || string.IsNullOrWhiteSpace(Description)
            || FirstChargeOffsetDays is null or < 1 or > 30
            || CheckoutMinutesToExpire is < 10 or > 1440
            || !IsProviderAvailable())
            return false;

        if (!Uri.TryCreate(PublicAppUrl, UriKind.Absolute, out var appUri)
            || appUri.Scheme != Uri.UriSchemeHttps
            || !appUri.IsDefaultPort
            || !string.IsNullOrEmpty(appUri.UserInfo)
            || !string.IsNullOrEmpty(appUri.Query)
            || !string.IsNullOrEmpty(appUri.Fragment))
            return false;

        if (!Uri.TryCreate(AsaasCheckoutUrlPrefix, UriKind.Absolute, out var checkoutUri)
            || checkoutUri.Scheme != Uri.UriSchemeHttps
            || !checkoutUri.IsDefaultPort
            || !string.IsNullOrEmpty(checkoutUri.UserInfo)
            || (checkoutUri.Host != "asaas.com" && checkoutUri.Host != "sandbox.asaas.com")
            || checkoutUri.AbsolutePath != "/checkoutSession/show"
            || !string.IsNullOrEmpty(checkoutUri.Fragment))
            return false;

        return true;
    }

    public bool IsProviderAvailable()
    {
        return IsApiAvailable()
            && !string.IsNullOrWhiteSpace(AsaasWebhookToken)
            && AsaasWebhookToken.Length >= 32;
    }

    public bool IsApiAvailable()
    {
        return !string.IsNullOrWhiteSpace(AsaasApiKey)
            && Uri.TryCreate(AsaasApiBaseUrl, UriKind.Absolute, out var apiUri)
            && apiUri.Scheme == Uri.UriSchemeHttps
            && apiUri.IsDefaultPort
            && string.IsNullOrEmpty(apiUri.UserInfo)
            && string.IsNullOrEmpty(apiUri.Query)
            && string.IsNullOrEmpty(apiUri.Fragment)
            && (apiUri.Host == "api.asaas.com" || apiUri.Host == "api-sandbox.asaas.com")
            && apiUri.AbsolutePath.TrimEnd('/').Equals("/v3", StringComparison.OrdinalIgnoreCase);
    }

    public Uri BuildCheckoutUri(string checkoutId)
    {
        if (string.IsNullOrWhiteSpace(AsaasCheckoutUrlPrefix))
            throw new InvalidOperationException("Checkout do Asaas não configurado.");

        var encodedId = Uri.EscapeDataString(checkoutId);
        var checkoutUrl = AsaasCheckoutUrlPrefix.Contains("{id}", StringComparison.Ordinal)
            ? AsaasCheckoutUrlPrefix.Replace("{id}", encodedId, StringComparison.Ordinal)
            : AsaasCheckoutUrlPrefix.EndsWith("?id=", StringComparison.Ordinal)
                ? AsaasCheckoutUrlPrefix + encodedId
                : AsaasCheckoutUrlPrefix + (AsaasCheckoutUrlPrefix.Contains('?') ? "&id=" : "?id=") + encodedId;
        var uri = new Uri(checkoutUrl);
        if (!Uri.TryCreate(AsaasCheckoutUrlPrefix, UriKind.Absolute, out var prefix)
            || prefix.Scheme != Uri.UriSchemeHttps
            || !prefix.IsDefaultPort
            || !string.IsNullOrEmpty(prefix.UserInfo)
            || prefix.AbsolutePath != "/checkoutSession/show"
            || !string.IsNullOrEmpty(prefix.Fragment)
            || (prefix.Host != "asaas.com" && prefix.Host != "sandbox.asaas.com")
            || uri.Host != prefix.Host
            || uri.Port != prefix.Port
            || uri.AbsolutePath != prefix.AbsolutePath)
            throw new InvalidOperationException("Checkout do Asaas inválido.");

        return uri;
    }

    public string CallbackUrl(string state) =>
        $"{PublicAppUrl!.TrimEnd('/')}/configuracao?secao=cobranca&asaas={Uri.EscapeDataString(state)}";
}
