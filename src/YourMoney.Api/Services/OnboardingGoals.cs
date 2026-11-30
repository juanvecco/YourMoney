namespace YourMoney.Api.Services;

public static class OnboardingGoals
{
    public static IReadOnlyList<string>? Resolve(IReadOnlyCollection<string>? selected, string? legacy)
    {
        if (selected != null)
        {
            if (selected.Count > 4 || selected.Count != selected.Distinct(StringComparer.Ordinal).Count()
                || selected.Any(goal => goal is not ("gastos" or "cartao" or "objetivos" or "saldo")))
                return null;
            return selected.Distinct(StringComparer.Ordinal).ToArray();
        }

        if (string.IsNullOrWhiteSpace(legacy)) return [];
        return legacy is "gastos" or "cartao" or "objetivos" or "saldo" ? [legacy] : null;
    }
}
