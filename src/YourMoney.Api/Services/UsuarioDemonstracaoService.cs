using Microsoft.EntityFrameworkCore;
using YourMoney.Application.Services;
using YourMoney.Domain.Entities;
using YourMoney.Domain.Enums;
using YourMoney.Infrastructure.Persistence;

namespace YourMoney.Api.Services;

public sealed class UsuarioDemonstracaoService : IUsuarioDemonstracaoService
{
    private readonly AppDbContext _dbContext;

    public UsuarioDemonstracaoService(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task CriarDadosIniciaisAsync(string usuarioId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(usuarioId))
            throw new ArgumentException("O usuário é obrigatório.", nameof(usuarioId));

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

        var jaPossuiDados = await _dbContext.ContaFinanceira.AnyAsync(c => c.UsuarioId == usuarioId, cancellationToken)
            || await _dbContext.Categorias.AnyAsync(c => c.UsuarioId == usuarioId, cancellationToken)
            || await _dbContext.Despesas.AnyAsync(d => d.UsuarioId == usuarioId, cancellationToken)
            || await _dbContext.Receitas.AnyAsync(r => r.UsuarioId == usuarioId, cancellationToken);

        if (jaPossuiDados)
        {
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        var wallet = await _dbContext.Carteiras.SingleOrDefaultAsync(
            item => item.UsuarioId == usuarioId && item.Principal,
            cancellationToken);
        if (wallet is null)
        {
            wallet = new Carteira(usuarioId, "Minha carteira", principal: true);
            _dbContext.Carteiras.Add(wallet);
        }
        // A interface existente usa o valor 1 para a árvore de categorias de despesas.
        // O backend aceita os valores 1 e 2 ao validar e consultar essas categorias.
        const TipoTransacao tipoCategoriaDespesa = TipoTransacao.Receita;
        var essencial = CriarCategoria("Essencial", tipoCategoriaDespesa, usuarioId);
        var flexivel = CriarCategoria("Flexível", tipoCategoriaDespesa, usuarioId);
        var financeira = CriarCategoria("Financeira", tipoCategoriaDespesa, usuarioId);

        var moradia = CriarCategoria("Moradia", tipoCategoriaDespesa, usuarioId, essencial.Id);
        var alimentacao = CriarCategoria("Alimentação", tipoCategoriaDespesa, usuarioId, essencial.Id);
        var transporte = CriarCategoria("Transporte", tipoCategoriaDespesa, usuarioId, essencial.Id);
        var saude = CriarCategoria("Saúde", tipoCategoriaDespesa, usuarioId, essencial.Id);
        var educacao = CriarCategoria("Educação", tipoCategoriaDespesa, usuarioId, essencial.Id);
        var comunicacao = CriarCategoria("Comunicação", tipoCategoriaDespesa, usuarioId, essencial.Id);
        var lazer = CriarCategoria("Lazer", tipoCategoriaDespesa, usuarioId, flexivel.Id);
        var assinaturas = CriarCategoria("Assinaturas", tipoCategoriaDespesa, usuarioId, flexivel.Id);
        var compras = CriarCategoria("Compras", tipoCategoriaDespesa, usuarioId, flexivel.Id);
        var encargos = CriarCategoria("Encargos financeiros", tipoCategoriaDespesa, usuarioId, financeira.Id);

        var aluguel = CriarCategoria("Aluguel", tipoCategoriaDespesa, usuarioId, moradia.Id);
        var condominio = CriarCategoria("Condomínio", tipoCategoriaDespesa, usuarioId, moradia.Id);
        var agua = CriarCategoria("Água", tipoCategoriaDespesa, usuarioId, moradia.Id);
        var energia = CriarCategoria("Energia elétrica", tipoCategoriaDespesa, usuarioId, moradia.Id);
        var gas = CriarCategoria("Gás", tipoCategoriaDespesa, usuarioId, moradia.Id);
        var mercado = CriarCategoria("Mercado", tipoCategoriaDespesa, usuarioId, alimentacao.Id);
        var feira = CriarCategoria("Feira", tipoCategoriaDespesa, usuarioId, alimentacao.Id);
        var padaria = CriarCategoria("Padaria", tipoCategoriaDespesa, usuarioId, alimentacao.Id);
        var combustivel = CriarCategoria("Combustível", tipoCategoriaDespesa, usuarioId, transporte.Id);
        var transporteApp = CriarCategoria("Transporte por aplicativo", tipoCategoriaDespesa, usuarioId, transporte.Id);
        var transportePublico = CriarCategoria("Transporte público", tipoCategoriaDespesa, usuarioId, transporte.Id);
        var estacionamento = CriarCategoria("Estacionamento", tipoCategoriaDespesa, usuarioId, transporte.Id);
        var manutencaoVeicular = CriarCategoria("Manutenção veicular", tipoCategoriaDespesa, usuarioId, transporte.Id);
        var seguro = CriarCategoria("Seguro", tipoCategoriaDespesa, usuarioId, transporte.Id);
        var academia = CriarCategoria("Academia", tipoCategoriaDespesa, usuarioId, saude.Id);
        var planoSaude = CriarCategoria("Plano de saúde", tipoCategoriaDespesa, usuarioId, saude.Id);
        var farmacia = CriarCategoria("Farmácia", tipoCategoriaDespesa, usuarioId, saude.Id);
        var dentista = CriarCategoria("Dentista", tipoCategoriaDespesa, usuarioId, saude.Id);
        var otica = CriarCategoria("Ótica", tipoCategoriaDespesa, usuarioId, saude.Id);
        var consultasExames = CriarCategoria("Consultas e exames", tipoCategoriaDespesa, usuarioId, saude.Id);
        var escolaFaculdade = CriarCategoria("Escola / Faculdade", tipoCategoriaDespesa, usuarioId, educacao.Id);
        var cursos = CriarCategoria("Cursos", tipoCategoriaDespesa, usuarioId, educacao.Id);
        var materialEscolar = CriarCategoria("Material escolar", tipoCategoriaDespesa, usuarioId, educacao.Id);
        var internet = CriarCategoria("Internet", tipoCategoriaDespesa, usuarioId, comunicacao.Id);
        var telefonia = CriarCategoria("Telefonia", tipoCategoriaDespesa, usuarioId, comunicacao.Id);
        var tv = CriarCategoria("TV", tipoCategoriaDespesa, usuarioId, comunicacao.Id);
        var restaurante = CriarCategoria("Restaurante", tipoCategoriaDespesa, usuarioId, lazer.Id);
        var passeios = CriarCategoria("Passeios", tipoCategoriaDespesa, usuarioId, lazer.Id);
        var cinemaShows = CriarCategoria("Cinema e shows", tipoCategoriaDespesa, usuarioId, lazer.Id);
        var viagens = CriarCategoria("Viagens", tipoCategoriaDespesa, usuarioId, lazer.Id);
        var jogos = CriarCategoria("Jogos", tipoCategoriaDespesa, usuarioId, lazer.Id);
        var streaming = CriarCategoria("Streaming", tipoCategoriaDespesa, usuarioId, assinaturas.Id);
        var vestuario = CriarCategoria("Vestuário", tipoCategoriaDespesa, usuarioId, compras.Id);
        var eletronicos = CriarCategoria("Eletrônicos", tipoCategoriaDespesa, usuarioId, compras.Id);
        var pet = CriarCategoria("Pet", tipoCategoriaDespesa, usuarioId, compras.Id);
        var livraria = CriarCategoria("Livraria", tipoCategoriaDespesa, usuarioId, compras.Id);
        var tarifasBancarias = CriarCategoria("Tarifas bancárias", tipoCategoriaDespesa, usuarioId, encargos.Id);
        var tarifasCartao = CriarCategoria("Tarifas de cartão", tipoCategoriaDespesa, usuarioId, encargos.Id);
        var jurosMultas = CriarCategoria("Juros e multas", tipoCategoriaDespesa, usuarioId, encargos.Id);
        var iof = CriarCategoria("IOF", tipoCategoriaDespesa, usuarioId, encargos.Id);

        _dbContext.Categorias.AddRange(
            essencial, flexivel, financeira,
            moradia, alimentacao, transporte, saude, educacao, comunicacao,
            lazer, assinaturas, compras, encargos,
            aluguel, condominio, agua, energia, gas,
            mercado, feira, padaria,
            combustivel, transporteApp, transportePublico, estacionamento, manutencaoVeicular, seguro,
            academia, planoSaude, farmacia, dentista, otica, consultasExames,
            escolaFaculdade, cursos, materialEscolar,
            internet, telefonia, tv,
            restaurante, passeios, cinemaShows, viagens, jogos, streaming,
            vestuario, eletronicos, pet, livraria,
            tarifasBancarias, tarifasCartao, jurosMultas, iof);
        await _dbContext.SaveChangesAsync(cancellationToken);

        _dbContext.RegrasNegocioUsuario.AddRange(
            RegraNegocioCatalogo.Todas.Select(rule => new RegraNegocioUsuario(usuarioId, rule.Codigo, rule.AtivaPorPadrao)));

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static Categoria CriarCategoria(
        string descricao,
        TipoTransacao tipo,
        string usuarioId,
        Guid? categoriaPaiId = null) => new(descricao, tipo, usuarioId, categoriaPaiId);
}
