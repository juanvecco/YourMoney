using YourMoney.Domain.Enums;

namespace YourMoney.Domain.Entities
{
    public class Investimento : BaseEntity
    {
        public string Nome { get; private set; }
        public string Descricao { get; private set; }
        public string Tipo { get; private set; }
        public decimal Quantidade { get; private set; }
        public decimal PrecoMedio { get; private set; }
        public string? CodigoAtivo { get; private set; }
        public string? Isin { get; private set; }
        public decimal? PrecoUnitarioAtual { get; private set; }
        public decimal ValorAtual { get; private set; }
        public DateTime DataInvestimento { get; private set; }
        public DateTime? MesReferencia { get; private set; }
        public DateTime? DataResgate { get; private set; }
        public bool Ativo { get; private set; }
        public Guid? ReceitaRecorrenteId { get; private set; }
        public virtual ReceitaRecorrente? ReceitaRecorrente { get; private set; }
        public Guid? OperacaoId { get; private set; }
        public Guid? GrupoObjetivoInvestimentoId { get; private set; }
        public virtual GrupoObjetivoInvestimento? GrupoObjetivoInvestimento { get; private set; }
        public virtual ICollection<InvestimentoAlocacaoObjetivo> AlocacoesObjetivos { get; private set; } = new List<InvestimentoAlocacaoObjetivo>();
        public TipoAtivo? TipoAtivo { get; private set; }

        private Investimento() { }

        public Investimento(
            string nome,
            string descricao,
            string tipo,
            decimal quantidade,
            decimal precoMedio,
            decimal valorAtual,
            DateTime dataInvestimento,
            DateTime mesReferencia,
            Guid? receitaRecorrenteId = null,
            Guid? operacaoId = null,
            Guid? grupoObjetivoInvestimentoId = null,
            TipoAtivo? tipoAtivo = null)
        {
            Id = Guid.NewGuid();
            AtualizarNome(nome);
            AtualizarDescricao(descricao);
            AtualizarTipo(tipo);
            AtualizarQuantidade(quantidade);
            AtualizarPrecoMedio(precoMedio);
            AtualizarValorAtual(valorAtual);
            AtualizarData(dataInvestimento);
            AtualizarMesReferencia(mesReferencia);
            DefinirReceitaRecorrente(receitaRecorrenteId);
            DefinirOperacao(operacaoId);
            AssociarGrupoObjetivo(grupoObjetivoInvestimentoId);
            ClassificarTipoAtivo(tipoAtivo);
            Ativo = true;
            DataResgate = null;
        }

        public Investimento(
            string nome,
            string descricao,
            string tipo,
            decimal quantidade,
            decimal precoMedio,
            decimal valorAtual,
            DateTime dataInvestimento,
            DateTime mesReferencia,
            string usuarioId,
            Guid? receitaRecorrenteId = null,
            Guid? operacaoId = null,
            Guid? grupoObjetivoInvestimentoId = null,
            TipoAtivo? tipoAtivo = null)
            : this(nome, descricao, tipo, quantidade, precoMedio, valorAtual, dataInvestimento, mesReferencia, receitaRecorrenteId, operacaoId, grupoObjetivoInvestimentoId, tipoAtivo)
        {
            DefinirUsuario(usuarioId);
        }

        public void AtualizarNome(string nome)
        {
            if (string.IsNullOrWhiteSpace(nome))
                throw new ArgumentException("Nome do investimento é obrigatório.");
            if (nome.Trim().Length > 100)
                throw new ArgumentException("Nome do investimento deve ter no máximo 100 caracteres.");
            Nome = nome.Trim();
        }

        public void AtualizarDescricao(string descricao)
        {
            var descricaoNormalizada = descricao?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(descricaoNormalizada))
                throw new ArgumentException("Descrição do investimento é obrigatória.");
            if (descricaoNormalizada.Length > 500)
                throw new ArgumentException("Descrição deve ter no máximo 500 caracteres.");
            Descricao = descricaoNormalizada;
        }

        public void AtualizarTipo(string tipo)
        {
            if (string.IsNullOrWhiteSpace(tipo))
                throw new ArgumentException("Tipo do investimento é obrigatório.");
            if (tipo.Trim().Length > 100)
                throw new ArgumentException("Tipo do investimento deve ter no máximo 100 caracteres.");
            Tipo = tipo.Trim();
        }

        public void AtualizarQuantidade(decimal quantidade)
        {
            if (quantidade <= 0)
                throw new ArgumentException("Quantidade deve ser maior que zero.");
            Quantidade = quantidade;
        }

        public void AtualizarPrecoMedio(decimal precoMedio)
        {
            if (precoMedio <= 0)
                throw new ArgumentException("Preço médio deve ser maior que zero.");
            PrecoMedio = precoMedio;
        }

        public void AtualizarCodigoAtivo(string? codigo)
        {
            var valor = codigo?.Trim();
            if (valor?.Length > 100) throw new ArgumentException("Código do ativo deve ter no máximo 100 caracteres.");
            CodigoAtivo = string.IsNullOrWhiteSpace(valor) ? null : valor;
        }

        public void AtualizarIsin(string? isin)
        {
            var valor = isin?.Trim();
            if (valor?.Length > 20) throw new ArgumentException("ISIN deve ter no máximo 20 caracteres.");
            Isin = string.IsNullOrWhiteSpace(valor) ? null : valor.ToUpperInvariant();
        }

        public bool CompletarIdentificadoresAtivo(string? codigo, string? isin)
        {
            var alterado = false;
            if (string.IsNullOrWhiteSpace(CodigoAtivo) && !string.IsNullOrWhiteSpace(codigo))
            {
                AtualizarCodigoAtivo(codigo);
                alterado = true;
            }
            if (string.IsNullOrWhiteSpace(Isin) && !string.IsNullOrWhiteSpace(isin))
            {
                AtualizarIsin(isin);
                alterado = true;
            }
            return alterado;
        }

        public void AtualizarPrecoUnitarioAtual(decimal? preco)
        {
            if (preco.HasValue && preco.Value <= 0)
                throw new ArgumentException("Cotação unitária atual deve ser maior que zero.");
            PrecoUnitarioAtual = preco;
        }

        public void AtualizarValorAtual(decimal novoValor)
        {
            if (novoValor <= 0)
                throw new ArgumentException("Valor atual deve ser maior que zero.");
            AjustarAlocacoesObjetivos(novoValor);
            ValorAtual = novoValor;
        }

        public void AdicionarAporte(decimal valor)
        {
            if (valor <= 0 || valor > 999999999.99m || valor != decimal.Round(valor, 2))
                throw new ArgumentException("Informe um aporte positivo com até duas casas decimais.");
            if (ValorAtual + valor > 9999999999999999.99m)
                throw new ArgumentException("O saldo após o aporte ultrapassa o limite permitido.");
            if (!Ativo)
                throw new InvalidOperationException("Não é possível aportar em um investimento resgatado.");

            // Distribui somente o acréscimo sem retirar centavos de outros destinos.
            AjustarAlocacoesObjetivos(ValorAtual + valor, somenteAcrescimo: true);
            ValorAtual += valor;
        }

        public void SubstituirAlocacoesObjetivos(IEnumerable<(GrupoObjetivoInvestimento Grupo, string Destino, decimal Valor)> alocacoes)
        {
            var novas = alocacoes?.ToList() ?? new List<(GrupoObjetivoInvestimento Grupo, string Destino, decimal Valor)>();
            if (novas.Select(x => (x.Grupo.Id, Destino: x.Destino.Trim().ToUpperInvariant())).Distinct().Count() != novas.Count)
                throw new ArgumentException("Cada objetivo e destino podem aparecer uma única vez por investimento.");
            if (novas.Any(x => string.IsNullOrWhiteSpace(x.Destino) || x.Destino.Trim().Length > 120))
                throw new ArgumentException("Informe um destino com até 120 caracteres para cada objetivo.");
            if (novas.Any(x => x.Valor <= 0 || x.Valor != decimal.Round(x.Valor, 2, MidpointRounding.AwayFromZero)))
                throw new ArgumentException("Cada valor destinado a um objetivo deve ser positivo e ter no máximo duas casas decimais.");
            if (novas.Count > 0 && novas.Sum(x => x.Valor) != ValorAtual)
                throw new ArgumentException("A soma dos valores destinados aos objetivos deve ser igual ao valor do investimento.");

            foreach (var atual in AlocacoesObjetivos.ToList())
            {
                var indice = novas.FindIndex(x => x.Grupo.Id == atual.GrupoObjetivoInvestimentoId
                    && string.Equals(x.Destino.Trim(), atual.Destino, StringComparison.OrdinalIgnoreCase));
                if (indice < 0)
                {
                    AlocacoesObjetivos.Remove(atual);
                    continue;
                }

                var correspondencia = novas[indice];
                atual.AtualizarDestino(correspondencia.Destino);
                atual.AtualizarValorAlocado(correspondencia.Valor);
                novas.RemoveAt(indice);
            }

            foreach (var (grupo, destino, valor) in novas)
                AlocacoesObjetivos.Add(new InvestimentoAlocacaoObjetivo(this, grupo, destino, valor));

            var todas = AlocacoesObjetivos.ToList();
            AssociarGrupoObjetivo(todas.Count == 1 ? todas[0].GrupoObjetivoInvestimento : null);
        }

        private void AjustarAlocacoesObjetivos(decimal novoValor, bool somenteAcrescimo = false)
        {
            if (AlocacoesObjetivos.Count == 0)
                return;

            var totalCentavos = decimal.ToInt64(decimal.Round(novoValor * 100m, 0, MidpointRounding.AwayFromZero));
            var alocacoes = AlocacoesObjetivos
                .OrderBy(x => x.GrupoObjetivoInvestimentoId)
                .ThenBy(x => x.Destino, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (totalCentavos < alocacoes.Count)
                throw new ArgumentException("O valor do investimento não comporta ao menos um centavo para cada objetivo associado.");

            var totalAnterior = alocacoes.Sum(x => x.ValorAlocado);
            if (totalAnterior <= 0)
                return;

            var centavosDistribuiveis = totalCentavos - (somenteAcrescimo
                ? decimal.ToInt64(totalAnterior * 100m)
                : alocacoes.Count);
            var partes = alocacoes.Select(x =>
            {
                var exato = centavosDistribuiveis * x.ValorAlocado / totalAnterior;
                var centavos = decimal.ToInt64(decimal.Floor(exato));
                var baseCentavos = somenteAcrescimo ? decimal.ToInt64(x.ValorAlocado * 100m) : 1;
                return (Alocacao: x, Centavos: centavos + baseCentavos, Resto: exato - centavos);
            }).ToList();
            var restantes = totalCentavos - partes.Sum(x => x.Centavos);
            var maioresRestos = partes.OrderByDescending(x => x.Resto)
                .ThenBy(x => x.Alocacao.GrupoObjetivoInvestimentoId)
                .ToList();
            for (var i = 0L; i < restantes; i++)
            {
                var indice = (int)(i % maioresRestos.Count);
                maioresRestos[indice] = (maioresRestos[indice].Alocacao,
                    maioresRestos[indice].Centavos + 1,
                    maioresRestos[indice].Resto);
            }

            foreach (var parte in partes)
            {
                var alocacao = maioresRestos.First(x => x.Alocacao == parte.Alocacao);
                parte.Alocacao.AtualizarValorAlocado(alocacao.Centavos / 100m);
            }
        }

        public void AtualizarData(DateTime data)
        {
            if (data == default)
                throw new ArgumentException("Data do investimento é obrigatória.");
            DataInvestimento = data.Date;
        }

        public void AtualizarMesReferencia(DateTime mesReferencia)
        {
            if (mesReferencia == default)
                throw new ArgumentException("Mês de referência é obrigatório.");

            MesReferencia = new DateTime(mesReferencia.Year, mesReferencia.Month, 1);
        }

        public void DefinirReceitaRecorrente(Guid? receitaRecorrenteId)
        {
            if (receitaRecorrenteId == Guid.Empty)
                throw new ArgumentException("Receita recorrente associada inválida.");

            ReceitaRecorrenteId = receitaRecorrenteId;
        }

        public void AssociarGrupoObjetivo(Guid? grupoObjetivoInvestimentoId)
        {
            if (grupoObjetivoInvestimentoId == Guid.Empty)
                throw new ArgumentException("Objetivo financeiro associado é inválido.");

            GrupoObjetivoInvestimentoId = grupoObjetivoInvestimentoId;
        }

        public void DesassociarGrupoObjetivo() => GrupoObjetivoInvestimentoId = null;

        public void AssociarGrupoObjetivo(GrupoObjetivoInvestimento? grupo)
        {
            GrupoObjetivoInvestimento = grupo;
            GrupoObjetivoInvestimentoId = grupo?.Id;
        }

        public void ClassificarTipoAtivo(TipoAtivo? tipoAtivo) => TipoAtivo = tipoAtivo;

        public void RemoverClassificacaoTipoAtivo() => TipoAtivo = null;

        private void DefinirOperacao(Guid? operacaoId)
        {
            if (operacaoId == Guid.Empty)
                throw new ArgumentException("Identificador da operação inválido.");

            OperacaoId = operacaoId;
        }

        public void Resgatar()
        {
            Ativo = false;
            DataResgate = DateTime.Now;
        }
    }
}
