using System;
using System.Collections.Generic;
using YourMoney.Domain.Enums;

namespace YourMoney.Domain.Entities
{
    public class Categoria : BaseEntity
    {
        public string Descricao { get; private set; }
        public TipoTransacao TipoTransacao { get; private set; }
        public TipoMovimentacaoCategoria TipoMovimentacao { get; private set; } = TipoMovimentacaoCategoria.Despesa;
        public string Icone { get; private set; } = "outros";
        public Guid? CategoriaPaiId { get; private set; }
        public Categoria CategoriaPai { get; private set; }
        //public ICollection<Categoria> Subcategorias { get; private set; }

        private Categoria() { }

        public Categoria(string descricao, TipoTransacao tipoTransacao, Guid? categoriaPaiId = null)
        {
            Id = Guid.NewGuid();
            AtualizarDescricao(descricao);
            TipoTransacao = tipoTransacao;
            CategoriaPaiId = categoriaPaiId;
            TipoMovimentacao = TipoMovimentacaoCategoria.Despesa;
            Icone = "outros";
        }

        public Categoria(
            string descricao,
            TipoTransacao tipoTransacao,
            TipoMovimentacaoCategoria tipoMovimentacao,
            string icone,
            Guid? categoriaPaiId = null)
        {
            Id = Guid.NewGuid();
            AtualizarDescricao(descricao);
            AtualizarClassificacao(tipoTransacao, tipoMovimentacao, icone, categoriaPaiId);
        }

        public void AtualizarDescricao(string descricao)
        {
            if (string.IsNullOrWhiteSpace(descricao))
                throw new ArgumentException("Descrição é obrigatória", nameof(descricao));

            Descricao = descricao.Trim();
        }

        public void Atualizar(string descricao, TipoTransacao tipoTransacao, Guid? categoriaPaiId)
        {
            AtualizarDescricao(descricao);
            TipoTransacao = tipoTransacao;
            CategoriaPaiId = categoriaPaiId;
        }

        public void Atualizar(
            string descricao,
            TipoTransacao tipoTransacao,
            TipoMovimentacaoCategoria tipoMovimentacao,
            string icone,
            Guid? categoriaPaiId)
        {
            AtualizarDescricao(descricao);
            AtualizarClassificacao(tipoTransacao, tipoMovimentacao, icone, categoriaPaiId);
        }

        public Categoria(string descricao, TipoTransacao tipoTransacao, string usuarioId, Guid? categoriaPaiId = null)
            : this(descricao, tipoTransacao, categoriaPaiId)
        {
            DefinirUsuario(usuarioId);
        }

        private void AtualizarClassificacao(
            TipoTransacao tipoTransacao,
            TipoMovimentacaoCategoria tipoMovimentacao,
            string icone,
            Guid? categoriaPaiId)
        {
            if (!Enum.IsDefined(tipoTransacao))
                throw new ArgumentException("Tipo de transação inválido.", nameof(tipoTransacao));
            if (!Enum.IsDefined(tipoMovimentacao))
                throw new ArgumentException("Tipo de movimentação inválido.", nameof(tipoMovimentacao));
            if (tipoMovimentacao == TipoMovimentacaoCategoria.Receita && categoriaPaiId.HasValue)
                throw new ArgumentException("Categorias de receita não podem ter categoria pai.", nameof(categoriaPaiId));

            var chaveIcone = string.IsNullOrWhiteSpace(icone) ? "outros" : icone.Trim().ToLowerInvariant();
            if (chaveIcone is not ("casa" or "saude" or "alimentacao" or "transporte" or "outros"))
                throw new ArgumentException("Ícone de categoria inválido.", nameof(icone));

            TipoTransacao = tipoTransacao;
            TipoMovimentacao = tipoMovimentacao;
            Icone = chaveIcone;
            CategoriaPaiId = categoriaPaiId;
        }

        //public void AtualizarDescricao(string descricao)
        //{
        //    Descricao = descricao?.Trim() ?? string.Empty;
        //}

        //public void Ativar() => Ativa = true;
        //public void Desativar() => Ativa = false;
    }
}
