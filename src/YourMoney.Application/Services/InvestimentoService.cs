using YourMoney.Application.DTOs;
using YourMoney.Application.Interfaces;
using YourMoney.Domain.Entities;
using YourMoney.Domain.Enums;
using YourMoney.Domain.Repositories;

namespace YourMoney.Application.Services
{
    public sealed class ConflitoOperacaoInvestimentoException : InvalidOperationException
    {
        public ConflitoOperacaoInvestimentoException()
            : base("O identificador da operação já foi utilizado com dados diferentes.") { }
    }

    public class InvestimentoService : IInvestimentoService
    {
        private readonly IInvestimentoRepository _investimentoRepository;
        private readonly IReceitaRecorrenteRepository _receitaRecorrenteRepository;
        private readonly IGrupoObjetivoInvestimentoRepository _grupoRepository;
        private readonly ICurrentUserService _currentUserService;

        public InvestimentoService(
            IInvestimentoRepository investimentoRepository,
            IReceitaRecorrenteRepository receitaRecorrenteRepository,
            IGrupoObjetivoInvestimentoRepository grupoRepository,
            ICurrentUserService currentUserService)
        {
            _investimentoRepository = investimentoRepository;
            _receitaRecorrenteRepository = receitaRecorrenteRepository;
            _grupoRepository = grupoRepository;
            _currentUserService = currentUserService;
        }

        public async Task AdicionarInvestimentoAsync(Investimento investimento)
        {
            if (investimento.ValorAtual <= 0)
                throw new ArgumentException("O valor do investimento deve ser maior que zero.");

            investimento.DefinirUsuario(_currentUserService.UserId);
            await _investimentoRepository.AdicionarAsync(investimento);
        }

        public async Task<InvestimentoResponse> AportarAsync(Guid id, AporteInvestimentoRequest request)
        {
            if (request is null || request.SaldoEsperado <= 0 || request.SaldoEsperado != NormalizarDecimal(request.SaldoEsperado))
                throw new ArgumentException("Informe o saldo esperado do investimento.");
            var investimento = await _investimentoRepository.SomarAporteAsync(
                id, _currentUserService.UserId, request.Valor, request.SaldoEsperado);
            return Mapear(investimento);
        }

        public async Task<CriarInvestimentoResponse> CriarInvestimentoAsync(CriarInvestimentoRequest request)
        {
            ValidarEscrita(request);
            if (request.OperacaoId == Guid.Empty)
                throw new ArgumentException("Identificador da operação é obrigatório.");

            var usuarioId = _currentUserService.UserId;
            var existente = await _investimentoRepository.ObterPorOperacaoIdAsync(request.OperacaoId, usuarioId);
            if (existente != null)
                return ResolverRepeticao(existente, request);

            await ValidarNovaAssociacaoAsync(request.ReceitaRecorrenteId);
            var alocacoes = await ValidarAlocacoesAsync(request, NormalizarDecimal(request.ValorAtual));
            var tipoAtivo = LerTipoAtivo(request.TipoAtivo);
            var investimento = new Investimento(
                request.Nome!,
                request.Descricao!,
                request.Tipo!,
                NormalizarPrecisaoAtivo(request.Quantidade),
                NormalizarPrecisaoAtivo(request.PrecoMedio),
                NormalizarDecimal(request.ValorAtual),
                request.DataInvestimento.Date,
                request.MesReferencia,
                usuarioId,
                request.ReceitaRecorrenteId,
                request.OperacaoId,
                null,
                tipoAtivo);
            investimento.AtualizarCodigoAtivo(request.CodigoAtivo);
            investimento.AtualizarIsin(request.Isin);
            investimento.AtualizarPrecoUnitarioAtual(request.PrecoUnitarioAtual.HasValue
                ? NormalizarPrecisaoAtivo(request.PrecoUnitarioAtual.Value) : null);
            investimento.SubstituirAlocacoesObjetivos(alocacoes ?? []);

            var persistido = await _investimentoRepository.AdicionarIdempotenteAsync(investimento);
            if (persistido.Id != investimento.Id)
                return ResolverRepeticao(persistido, request);

            return MapearCriacao(persistido, true);
        }

        public async Task<InvestimentoResponse> AtualizarInvestimentoAsync(Guid id, AtualizarInvestimentoRequest request)
        {
            ValidarEscrita(request);
            var investimento = await ObterInvestimentoAsync(id);

            if (request.ReceitaRecorrenteId != investimento.ReceitaRecorrenteId)
                await ValidarNovaAssociacaoAsync(request.ReceitaRecorrenteId);
            var alocacoes = await ValidarAlocacoesAsync(request, NormalizarDecimal(request.ValorAtual), investimento);
            var tipoAtivo = LerTipoAtivo(request.TipoAtivo);

            investimento.AtualizarNome(request.Nome!);
            investimento.AtualizarDescricao(request.Descricao!);
            investimento.AtualizarTipo(request.Tipo!);
            investimento.AtualizarQuantidade(NormalizarPrecisaoAtivo(request.Quantidade));
            investimento.AtualizarPrecoMedio(NormalizarPrecisaoAtivo(request.PrecoMedio));
            investimento.AtualizarValorAtual(NormalizarDecimal(request.ValorAtual));
            investimento.AtualizarCodigoAtivo(request.CodigoAtivo);
            investimento.AtualizarIsin(request.Isin);
            investimento.AtualizarPrecoUnitarioAtual(request.PrecoUnitarioAtual.HasValue
                ? NormalizarPrecisaoAtivo(request.PrecoUnitarioAtual.Value) : null);
            investimento.AtualizarData(request.DataInvestimento);
            investimento.AtualizarMesReferencia(request.MesReferencia);
            investimento.DefinirReceitaRecorrente(request.ReceitaRecorrenteId);
            if (alocacoes is not null)
                investimento.SubstituirAlocacoesObjetivos(alocacoes);
            investimento.ClassificarTipoAtivo(tipoAtivo);

            await _investimentoRepository.AtualizarAsync(investimento);
            return Mapear(investimento);
        }

        public async Task<InvestimentoResponse> AtualizarDadosReconciliadosAsync(
            Guid id,
            string descricao,
            DateTime data,
            decimal valorAtual)
        {
            if (string.IsNullOrWhiteSpace(descricao))
                throw new ArgumentException("A descrição do investimento é obrigatória.");
            if (valorAtual <= 0 || valorAtual != decimal.Round(valorAtual, 2, MidpointRounding.AwayFromZero))
                throw new ArgumentException("O valor atual deve ser positivo e ter no máximo duas casas decimais.");

            var investimento = await ObterInvestimentoAsync(id);
            if (!investimento.Ativo)
                throw new InvalidOperationException("Investimentos inativos não podem ser substituídos por uma transação Open Finance.");

            investimento.AtualizarDescricao(descricao);
            investimento.AtualizarData(data);
            investimento.AtualizarValorAtual(valorAtual);
            await _investimentoRepository.AtualizarAsync(investimento);
            return Mapear(investimento);
        }

        public Task<Investimento> GetInvestimentoByIdAsync(Guid id) => ObterInvestimentoAsync(id);

        public async Task<InvestimentoResponse> ObterPorIdAsync(Guid id)
        {
            return Mapear(await ObterInvestimentoAsync(id));
        }

        public async Task<CarteiraInvestimentosConsolidadaResponse> ObterConsolidadoAsync(FiltroOrganizacaoInvestimentos? filtro = null)
        {
            filtro ??= new FiltroOrganizacaoInvestimentos();
            ValidarFiltro(filtro);
            var usuarioId = _currentUserService.UserId;
            var tipoAtivoFiltro = LerTipoAtivo(filtro.TipoAtivo);
            if (filtro.GrupoObjetivoId.HasValue &&
                await _grupoRepository.ObterAsync(filtro.GrupoObjetivoId.Value, usuarioId, false) == null)
                throw new KeyNotFoundException("Objetivo financeiro não encontrado.");
            var mesAtual = ReceitaRecorrente.NormalizarMesReferencia(DateTime.Today);
            var investimentos = await _investimentoRepository.ListarConsolidadoAsync(usuarioId);
            var marcadas = await _receitaRecorrenteRepository.ListarReservasSalariaisAtivasAsync(usuarioId, mesAtual);
            var acumulados = investimentos
                .Where(i => i.ReceitaRecorrenteId.HasValue)
                .GroupBy(i => i.ReceitaRecorrenteId!.Value)
                .ToDictionary(g => g.Key, g => g.Sum(i => i.ValorAtual));

            var rendas = investimentos
                .Where(i => i.ReceitaRecorrente != null)
                .Select(i => i.ReceitaRecorrente!)
                .Concat(marcadas)
                .GroupBy(r => r.Id)
                .Select(g => g.First())
                .OrderBy(r => r.Descricao)
                .ThenBy(r => r.Id)
                .ToList();

            IEnumerable<Investimento> consulta = investimentos;
            if (filtro.GrupoObjetivoId.HasValue)
                consulta = consulta.Where(i => ValorAlocado(i, filtro.GrupoObjetivoId.Value) > 0);
            else if (filtro.SemGrupo)
                consulta = consulta.Where(i => i.AlocacoesObjetivos.Count == 0 && i.GrupoObjetivoInvestimentoId == null);

            if (tipoAtivoFiltro.HasValue)
                consulta = consulta.Where(i => i.TipoAtivo == tipoAtivoFiltro.Value);
            else if (filtro.NaoClassificado)
                consulta = consulta.Where(i => i.TipoAtivo == null);

            var filtrados = consulta
                .OrderByDescending(i => i.DataInvestimento)
                .ThenByDescending(i => i.Id)
                .ToList();

            var distribuicao = CalcularSubtotaisPorGrupo(investimentos);
            var distribuicaoPorTipoAtivo = CalcularSubtotaisPorTipoAtivo(investimentos);
            var carteiraCompleta = filtrados.Count == investimentos.Count;
            return new CarteiraInvestimentosConsolidadaResponse
            {
                TotalInvestido = investimentos.Sum(i => i.ValorAtual),
                TotalFiltrado = filtro.GrupoObjetivoId.HasValue
                    ? filtrados.Sum(i => ValorAlocado(i, filtro.GrupoObjetivoId.Value))
                    : filtrados.Sum(i => i.ValorAtual),
                Itens = filtrados.Select(Mapear).ToList(),
                Reservas = rendas.Select(r => MapearReserva(
                    r,
                    acumulados.GetValueOrDefault(r.Id),
                    mesAtual)).ToList(),
                DistribuicaoCarteira = distribuicao,
                DistribuicaoPorTipoAtivo = distribuicaoPorTipoAtivo,
                SubtotaisPorGrupo = carteiraCompleta ? distribuicao : CalcularSubtotaisPorGrupo(filtrados),
                SubtotaisPorTipoAtivo = carteiraCompleta ? distribuicaoPorTipoAtivo : CalcularSubtotaisPorTipoAtivo(filtrados)
            };
        }

        public async Task RemoverInvestimentoAsync(Guid id)
        {
            _ = await ObterInvestimentoAsync(id);
            await _investimentoRepository.RemoverAsync(id, _currentUserService.UserId);
        }

        public async Task AtualizarAsync(Investimento investimento)
        {
            _ = await ObterInvestimentoAsync(investimento.Id);
            investimento.DefinirUsuario(_currentUserService.UserId);
            await _investimentoRepository.AtualizarAsync(investimento);
        }

        public async Task<List<InvestimentoResponse>> ListarAsync()
        {
            var investimentos = await _investimentoRepository.ListarAsync(_currentUserService.UserId);
            return investimentos.Select(Mapear).ToList();
        }

        public async Task<List<InvestimentoResponse>> ObterPorMesAnoAsync(int mes, int ano)
        {
            var investimentos = await _investimentoRepository.ObterPorMesAnoAsync(mes, ano, _currentUserService.UserId);
            return investimentos.Select(Mapear).ToList();
        }

        private async Task<Investimento> ObterInvestimentoAsync(Guid id)
        {
            var investimento = await _investimentoRepository.GetByIdAsync(id, _currentUserService.UserId);
            return investimento ?? throw new InvalidOperationException("Investimento não encontrado.");
        }

        private async Task ValidarNovaAssociacaoAsync(Guid? receitaRecorrenteId)
        {
            if (!receitaRecorrenteId.HasValue)
                return;

            var receita = await _receitaRecorrenteRepository.ObterPorIdAsync(
                receitaRecorrenteId.Value,
                _currentUserService.UserId);
            if (receita == null || !Elegivel(receita, ReceitaRecorrente.NormalizarMesReferencia(DateTime.Today)))
                throw new ArgumentException("A receita recorrente selecionada não é um salário de renda disponível elegível.");
        }

        private async Task<GrupoObjetivoInvestimento?> ValidarGrupoAsync(Guid? grupoObjetivoId)
        {
            if (!grupoObjetivoId.HasValue)
                return null;
            return await _grupoRepository.ObterAsync(grupoObjetivoId.Value, _currentUserService.UserId, true)
                ?? throw new KeyNotFoundException("Objetivo financeiro selecionado não está disponível.");
        }

        private const string DestinoLegado = "Destino não informado";

        private async Task<List<(GrupoObjetivoInvestimento Grupo, string Destino, decimal Valor)>?> ValidarAlocacoesAsync(
            InvestimentoWriteRequest request,
            decimal valorAtual,
            Investimento? investimentoExistente = null)
        {
            if (request.AlocacoesObjetivos is not null)
            {
                var itens = request.AlocacoesObjetivos;
                if (itens.Count == 0)
                    return [];
                if (itens.Any(x => x.GrupoObjetivoId == Guid.Empty
                    || x.ValorAlocado <= 0
                    || x.ValorAlocado != NormalizarDecimal(x.ValorAlocado)))
                    throw new ArgumentException("Informe um valor positivo, com até duas casas decimais, para cada objetivo.");
                var destinos = itens.Select(x => NormalizarDestino(x.Destino)).ToArray();
                if (itens.Select((item, index) => (item.GrupoObjetivoId, Destino: destinos[index].ToUpperInvariant()))
                    .Distinct().Count() != itens.Count)
                    throw new ArgumentException("Cada combinação de objetivo e destino pode aparecer uma única vez por investimento.");
                if (itens.Sum(x => x.ValorAlocado) != valorAtual)
                    throw new ArgumentException("A soma dos valores destinados aos objetivos deve ser igual ao valor do investimento.");

                var alocacoes = new List<(GrupoObjetivoInvestimento Grupo, string Destino, decimal Valor)>(itens.Count);
                for (var indice = 0; indice < itens.Count; indice++)
                {
                    var item = itens[indice];
                    var grupo = await ValidarGrupoAsync(item.GrupoObjetivoId);
                    if (grupo is null)
                        throw new KeyNotFoundException("Objetivo financeiro selecionado não está disponível.");
                    alocacoes.Add((grupo, destinos[indice], item.ValorAlocado));
                }
                return alocacoes;
            }

            if (request.GrupoObjetivoId.HasValue)
            {
                var grupo = await ValidarGrupoAsync(request.GrupoObjetivoId);
                return grupo is null ? [] : [(grupo, DestinoLegado, valorAtual)];
            }

            // Older Open Finance clients omit the allocation array. Keep and proportionally
            // adjust multi-objective allocations when they only refresh market values.
            if (investimentoExistente is not null
                && !investimentoExistente.GrupoObjetivoInvestimentoId.HasValue
                && investimentoExistente.AlocacoesObjetivos.Count > 0)
                return null;

            return [];
        }

        private static decimal ValorAlocado(Investimento investimento, Guid grupoObjetivoId)
        {
            if (investimento.AlocacoesObjetivos.Count > 0)
                return investimento.AlocacoesObjetivos
                    .Where(a => a.GrupoObjetivoInvestimentoId == grupoObjetivoId)
                    .Sum(a => a.ValorAlocado);
            return investimento.GrupoObjetivoInvestimentoId == grupoObjetivoId ? investimento.ValorAtual : 0m;
        }

        private static List<SubtotalGrupoInvestimentoResponse> CalcularSubtotaisPorGrupo(List<Investimento> investimentos)
        {
            var itens = new List<(Guid? GrupoId, string Nome, Guid InvestimentoId, decimal Valor)>();
            foreach (var investimento in investimentos)
            {
                if (investimento.AlocacoesObjetivos.Count > 0)
                {
                    itens.AddRange(investimento.AlocacoesObjetivos.Select(a => (
                        (Guid?)a.GrupoObjetivoInvestimentoId,
                        a.GrupoObjetivoInvestimento?.Nome ?? "Objetivo",
                        investimento.Id,
                        a.ValorAlocado)));
                }
                else
                {
                    itens.Add((investimento.GrupoObjetivoInvestimentoId,
                        investimento.GrupoObjetivoInvestimento?.Nome ?? "Sem grupo",
                        investimento.Id,
                        investimento.ValorAtual));
                }
            }

            return itens
                .GroupBy(x => new { x.GrupoId, x.Nome })
                .Select(g => new SubtotalGrupoInvestimentoResponse
                {
                    GrupoObjetivoId = g.Key.GrupoId,
                    Nome = g.Key.Nome,
                    QuantidadeInvestimentos = g.Select(x => x.InvestimentoId).Distinct().Count(),
                    ValorAtual = g.Sum(x => x.Valor)
                })
                .OrderBy(g => g.GrupoObjetivoId == null ? 1 : 0)
                .ThenBy(g => g.Nome)
                .ThenBy(g => g.GrupoObjetivoId)
                .ToList();
        }

        private static List<SubtotalTipoAtivoInvestimentoResponse> CalcularSubtotaisPorTipoAtivo(List<Investimento> investimentos)
        {
            return investimentos
                .GroupBy(i => i.TipoAtivo)
                .Select(g => new SubtotalTipoAtivoInvestimentoResponse
                {
                    TipoAtivo = g.Key?.ToString(),
                    Nome = RotuloTipoAtivo(g.Key),
                    QuantidadeInvestimentos = g.Count(),
                    ValorAtual = g.Sum(i => i.ValorAtual)
                })
                .OrderBy(g => g.TipoAtivo == null ? 1 : 0)
                .ThenBy(g => g.Nome)
                .ToList();
        }

        private static TipoAtivo? LerTipoAtivo(string? codigo)
        {
            if (string.IsNullOrWhiteSpace(codigo))
                return null;
            if (!Enum.TryParse<TipoAtivo>(codigo, false, out var tipo) || !Enum.IsDefined(tipo))
                throw new ArgumentException("Tipo de ativo inválido.");
            return tipo;
        }

        private static void ValidarFiltro(FiltroOrganizacaoInvestimentos filtro)
        {
            if (filtro.GrupoObjetivoId.HasValue && filtro.SemGrupo)
                throw new ArgumentException("Informe um objetivo ou selecione apenas investimentos sem grupo, não ambos.");
            if (!string.IsNullOrWhiteSpace(filtro.TipoAtivo) && filtro.NaoClassificado)
                throw new ArgumentException("Informe um tipo de ativo ou selecione apenas investimentos não classificados, não ambos.");
        }

        private static bool Elegivel(ReceitaRecorrente receita, DateTime mes)
        {
            return receita.EhSalario
                && receita.Natureza == NaturezaReceita.RendaDisponivel
                && receita.EstaElegivelParaMes(mes);
        }

        private static void ValidarEscrita(InvestimentoWriteRequest request)
        {
            if (request == null)
                throw new ArgumentException("Dados do investimento são obrigatórios.");
            if (string.IsNullOrWhiteSpace(request.Nome))
                throw new ArgumentException("Nome do investimento é obrigatório.");
            if (request.Nome.Trim().Length > 100)
                throw new ArgumentException("Nome do investimento deve ter no máximo 100 caracteres.");
            if (string.IsNullOrWhiteSpace(request.Descricao))
                throw new ArgumentException("Descrição do investimento é obrigatória.");
            if (request.Descricao.Trim().Length > 500)
                throw new ArgumentException("Descrição deve ter no máximo 500 caracteres.");
            if (string.IsNullOrWhiteSpace(request.Tipo))
                throw new ArgumentException("Tipo do investimento é obrigatório.");
            if (request.Tipo.Trim().Length > 100)
                throw new ArgumentException("Tipo do investimento deve ter no máximo 100 caracteres.");
            if (request.Quantidade <= 0)
                throw new ArgumentException("Quantidade deve ser maior que zero.");
            if (request.PrecoMedio <= 0)
                throw new ArgumentException("Preço médio deve ser maior que zero.");
            if (request.ValorAtual <= 0)
                throw new ArgumentException("Valor atual deve ser maior que zero.");
            if (request.CodigoAtivo?.Trim().Length > 100)
                throw new ArgumentException("Código do ativo deve ter no máximo 100 caracteres.");
            if (request.Isin?.Trim().Length > 20)
                throw new ArgumentException("ISIN deve ter no máximo 20 caracteres.");
            if (request.PrecoUnitarioAtual.HasValue && request.PrecoUnitarioAtual.Value <= 0)
                throw new ArgumentException("Cotação unitária atual deve ser maior que zero.");
            if (request.Quantidade != NormalizarPrecisaoAtivo(request.Quantidade)
                || request.PrecoMedio != NormalizarPrecisaoAtivo(request.PrecoMedio)
                || (request.PrecoUnitarioAtual.HasValue
                    && request.PrecoUnitarioAtual.Value != NormalizarPrecisaoAtivo(request.PrecoUnitarioAtual.Value)))
                throw new ArgumentException("Quantidade e preços unitários aceitam até oito casas decimais.");
            if (request.DataInvestimento == default)
                throw new ArgumentException("Data do investimento é obrigatória.");
            if (request.MesReferencia == default)
                throw new ArgumentException("Mês de referência é obrigatório.");
            if (request.AlocacoesObjetivos is not null)
            {
                if (request.AlocacoesObjetivos.Any(a => a.GrupoObjetivoId == Guid.Empty
                    || a.ValorAlocado <= 0
                    || a.ValorAlocado != NormalizarDecimal(a.ValorAlocado)))
                    throw new ArgumentException("Informe um valor positivo, com até duas casas decimais, para cada objetivo.");
                var destinos = request.AlocacoesObjetivos.Select(a => NormalizarDestino(a.Destino)).ToArray();
                if (request.AlocacoesObjetivos.Select((item, indice) =>
                        (item.GrupoObjetivoId, Destino: destinos[indice].ToUpperInvariant()))
                    .Distinct().Count() != request.AlocacoesObjetivos.Count)
                    throw new ArgumentException("Cada combinação de objetivo e destino pode aparecer uma única vez por investimento.");
                if (request.AlocacoesObjetivos.Count > 0
                    && request.AlocacoesObjetivos.Sum(a => a.ValorAlocado) != NormalizarDecimal(request.ValorAtual))
                    throw new ArgumentException("A soma dos valores destinados aos objetivos deve ser igual ao valor do investimento.");
            }
        }

        private static CriarInvestimentoResponse ResolverRepeticao(Investimento existente, CriarInvestimentoRequest request)
        {
            if (!MesmoConteudo(existente, request))
                throw new ConflitoOperacaoInvestimentoException();
            return MapearCriacao(existente, false);
        }

        private static bool MesmoConteudo(Investimento investimento, CriarInvestimentoRequest request)
        {
            var mes = new DateTime(request.MesReferencia.Year, request.MesReferencia.Month, 1);
            return investimento.Nome == request.Nome!.Trim()
                && investimento.Descricao == request.Descricao!.Trim()
                && investimento.Tipo == request.Tipo!.Trim()
                && investimento.Quantidade == NormalizarPrecisaoAtivo(request.Quantidade)
                && investimento.PrecoMedio == NormalizarPrecisaoAtivo(request.PrecoMedio)
                && investimento.ValorAtual == NormalizarDecimal(request.ValorAtual)
                && investimento.CodigoAtivo == (string.IsNullOrWhiteSpace(request.CodigoAtivo) ? null : request.CodigoAtivo.Trim())
                && investimento.Isin == (string.IsNullOrWhiteSpace(request.Isin) ? null : request.Isin.Trim().ToUpperInvariant())
                && investimento.PrecoUnitarioAtual == (request.PrecoUnitarioAtual.HasValue
                    ? NormalizarPrecisaoAtivo(request.PrecoUnitarioAtual.Value) : null)
                && investimento.DataInvestimento == request.DataInvestimento.Date
                && investimento.MesReferencia == mes
                && investimento.ReceitaRecorrenteId == request.ReceitaRecorrenteId
                && investimento.GrupoObjetivoInvestimentoId == GrupoObjetivoLegadoSolicitado(request)
                && MesmoAlocacoes(investimento, request)
                && investimento.TipoAtivo == LerTipoAtivo(request.TipoAtivo);
        }

        private static bool MesmoAlocacoes(Investimento investimento, InvestimentoWriteRequest request)
        {
            List<(Guid GrupoObjetivoInvestimentoId, string Destino, decimal ValorAlocado)> atuais = investimento.AlocacoesObjetivos.Count > 0
                ? investimento.AlocacoesObjetivos
                    .Select(a => (a.GrupoObjetivoInvestimentoId, Destino: a.Destino.ToUpperInvariant(), a.ValorAlocado))
                    .OrderBy(a => a.GrupoObjetivoInvestimentoId)
                    .ThenBy(a => a.Destino, StringComparer.Ordinal)
                    .ToList()
                : investimento.GrupoObjetivoInvestimentoId.HasValue
                    ? [(investimento.GrupoObjetivoInvestimentoId.Value, Destino: DestinoLegado.ToUpperInvariant(), investimento.ValorAtual)]
                    : new List<(Guid GrupoObjetivoInvestimentoId, string Destino, decimal ValorAlocado)>();
            List<(Guid GrupoObjetivoId, string Destino, decimal ValorAlocado)> solicitadas = request.AlocacoesObjetivos is not null
                ? request.AlocacoesObjetivos.Select(a => (
                        a.GrupoObjetivoId,
                        Destino: NormalizarDestino(a.Destino).ToUpperInvariant(),
                        ValorAlocado: NormalizarDecimal(a.ValorAlocado)))
                    .OrderBy(a => a.GrupoObjetivoId)
                    .ThenBy(a => a.Destino, StringComparer.Ordinal)
                    .ToList()
                : request.GrupoObjetivoId.HasValue
                    ? [(request.GrupoObjetivoId.Value, Destino: DestinoLegado.ToUpperInvariant(), ValorAlocado: NormalizarDecimal(request.ValorAtual))]
                    : new List<(Guid GrupoObjetivoId, string Destino, decimal ValorAlocado)>();
            return atuais.SequenceEqual(solicitadas);
        }

        private static string NormalizarDestino(string? destino)
        {
            if (string.IsNullOrWhiteSpace(destino))
                return DestinoLegado;
            var resultado = destino.Trim();
            if (resultado.Length > 120)
                throw new ArgumentException("O destino deve ter no máximo 120 caracteres.");
            return resultado;
        }

        private static Guid? GrupoObjetivoLegadoSolicitado(InvestimentoWriteRequest request) =>
            request.AlocacoesObjetivos is null
                ? request.GrupoObjetivoId
                : request.AlocacoesObjetivos.Count == 1
                    ? request.AlocacoesObjetivos[0].GrupoObjetivoId
                    : null;

        private static decimal NormalizarDecimal(decimal valor) =>
            decimal.Round(valor, 2, MidpointRounding.AwayFromZero);

        private static decimal NormalizarPrecisaoAtivo(decimal valor) =>
            decimal.Round(valor, 8, MidpointRounding.AwayFromZero);

        private static CriarInvestimentoResponse MapearCriacao(Investimento investimento, bool criadoAgora)
        {
            var response = new CriarInvestimentoResponse { CriadoAgora = criadoAgora };
            PreencherResponse(response, investimento);
            return response;
        }

        private static InvestimentoResponse Mapear(Investimento investimento)
        {
            var response = new InvestimentoResponse();
            PreencherResponse(response, investimento);
            response.MesReferencia ??= new DateTime(investimento.DataInvestimento.Year, investimento.DataInvestimento.Month, 1);
            return response;
        }

        private static void PreencherResponse(InvestimentoResponse response, Investimento investimento)
        {
            response.Id = investimento.Id;
            response.Nome = investimento.Nome;
            response.Descricao = investimento.Descricao;
            response.Tipo = investimento.Tipo;
            response.Quantidade = investimento.Quantidade;
            response.PrecoMedio = investimento.PrecoMedio;
            response.CodigoAtivo = investimento.CodigoAtivo;
            response.Isin = investimento.Isin;
            response.PrecoUnitarioAtual = investimento.PrecoUnitarioAtual;
            response.ValorAtual = investimento.ValorAtual;
            response.DataInvestimento = investimento.DataInvestimento;
            response.MesReferencia = investimento.MesReferencia;
            response.DataResgate = investimento.DataResgate;
            response.Ativo = investimento.Ativo;
            response.ReceitaRecorrenteId = investimento.ReceitaRecorrenteId;
            response.GrupoObjetivoId = investimento.GrupoObjetivoInvestimentoId;
            response.TipoAtivo = investimento.TipoAtivo?.ToString();
            response.AlocacoesObjetivos = investimento.AlocacoesObjetivos
                .Select(a => new InvestimentoAlocacaoObjetivoResponse
                {
                    GrupoObjetivoId = a.GrupoObjetivoInvestimentoId,
                    NomeObjetivo = a.GrupoObjetivoInvestimento?.Nome ?? string.Empty,
                    Destino = a.Destino,
                    ValorAlocado = a.ValorAlocado
                })
                .ToList();
            if (response.AlocacoesObjetivos.Count == 0 && investimento.GrupoObjetivoInvestimentoId.HasValue)
            {
                response.AlocacoesObjetivos.Add(new InvestimentoAlocacaoObjetivoResponse
                {
                    GrupoObjetivoId = investimento.GrupoObjetivoInvestimentoId.Value,
                    NomeObjetivo = investimento.GrupoObjetivoInvestimento?.Nome ?? string.Empty,
                    Destino = DestinoLegado,
                    ValorAlocado = investimento.ValorAtual
                });
            }
            if (investimento.GrupoObjetivoInvestimento != null)
            {
                response.GrupoObjetivo = new GrupoObjetivoResumoResponse
                {
                    Id = investimento.GrupoObjetivoInvestimento.Id,
                    Nome = investimento.GrupoObjetivoInvestimento.Nome
                };
            }
            if (investimento.ReceitaRecorrente != null)
            {
                var mes = ReceitaRecorrente.NormalizarMesReferencia(DateTime.Today);
                response.ReservaAssociada = new ReservaAssociadaInvestimentoResponse
                {
                    Descricao = investimento.ReceitaRecorrente.Descricao,
                    ContaDescricao = investimento.ReceitaRecorrente.ContaFinanceira?.Descricao ?? string.Empty,
                    Ativa = investimento.ReceitaRecorrente.Ativa,
                    ElegivelParaNovaAssociacao = Elegivel(investimento.ReceitaRecorrente, mes)
                };
            }
        }

        private static ReservaSalarialResponse MapearReserva(ReceitaRecorrente receita, decimal acumulado, DateTime mes)
        {
            return new ReservaSalarialResponse
            {
                ReceitaRecorrenteId = receita.Id,
                Descricao = receita.Descricao,
                ContaDescricao = receita.ContaFinanceira?.Descricao ?? string.Empty,
                Ativa = receita.Ativa,
                ElegivelParaNovaAssociacao = Elegivel(receita, mes),
                ValorMensal = receita.ValorPrevisto,
                ValorAcumulado = acumulado,
                MetaSeisMeses = CalcularMeta(6, receita.ValorPrevisto, acumulado),
                MetaDozeMeses = CalcularMeta(12, receita.ValorPrevisto, acumulado)
            };
        }

        private static ProgressoMetaReservaResponse CalcularMeta(int meses, decimal mensal, decimal acumulado)
        {
            var meta = mensal * meses;
            return new ProgressoMetaReservaResponse
            {
                Meses = meses,
                ValorMeta = meta,
                ValorRestante = Math.Max(meta - acumulado, 0m),
                PercentualAlcancado = meta == 0m
                    ? 0m
                    : decimal.Round(acumulado / meta * 100m, 2, MidpointRounding.AwayFromZero)
            };
        }

        private static string RotuloTipoAtivo(TipoAtivo? tipo) => tipo switch
        {
            TipoAtivo.FundoInvestimento => "Fundo de investimento",
            TipoAtivo.Exterior => "Investimento no exterior",
            TipoAtivo.Criptomoeda => "Criptomoeda",
            TipoAtivo.RendaFixa => "Renda fixa",
            TipoAtivo.Acoes => "Ações",
            TipoAtivo.Outros => "Outros",
            _ => "Não classificado"
        };
    }
}
