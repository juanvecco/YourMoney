namespace YourMoney.Domain.Entities;

public sealed class PluggyExpenseCategoryMapping : BaseEntity
{
    private PluggyExpenseCategoryMapping() { }

    public PluggyExpenseCategoryMapping(
        string providerCategoryId,
        string providerDescription,
        Guid? idCategoria,
        bool requiresConfirmation)
    {
        Id = Guid.NewGuid();
        Atualizar(providerCategoryId, providerDescription, idCategoria, requiresConfirmation);
    }

    public string ProviderCategoryId { get; private set; } = string.Empty;
    public string ProviderDescription { get; private set; } = string.Empty;
    public Guid? IdCategoria { get; private set; }
    public bool RequiresConfirmation { get; private set; }

    public void Atualizar(
        string providerCategoryId,
        string providerDescription,
        Guid? idCategoria,
        bool requiresConfirmation)
    {
        if (string.IsNullOrWhiteSpace(providerCategoryId) || providerCategoryId.Trim().Length > 64)
            throw new ArgumentException("A categoria de origem da Pluggy é inválida.", nameof(providerCategoryId));
        if (string.IsNullOrWhiteSpace(providerDescription) || providerDescription.Trim().Length > 255)
            throw new ArgumentException("Informe o nome da categoria de origem.", nameof(providerDescription));
        if (requiresConfirmation && idCategoria.HasValue)
            throw new ArgumentException("Uma categoria que exige confirmação não pode ter destino automático.");
        if (!requiresConfirmation && !idCategoria.HasValue)
            throw new ArgumentException("Escolha uma categoria do YourMoney ou marque a categoria para confirmação manual.");

        ProviderCategoryId = providerCategoryId.Trim();
        ProviderDescription = providerDescription.Trim();
        IdCategoria = idCategoria;
        RequiresConfirmation = requiresConfirmation;
    }
}
