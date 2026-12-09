namespace YourMoney.Application.Exceptions
{
    public sealed class CategoriaDuplicadaException : InvalidOperationException
    {
        public CategoriaDuplicadaException()
            : base("Já existe uma categoria com esse nome neste grupo.")
        {
        }
    }
}
