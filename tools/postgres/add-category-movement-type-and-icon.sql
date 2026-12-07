-- Alteracao aditiva para o piloto PostgreSQL.
-- Exigir backup verificado. Nao executar migrations EF Core SQL Server nesta base.
BEGIN;

ALTER TABLE public."tbCategoria"
    ADD COLUMN IF NOT EXISTS "TipoMovimentacao" integer NOT NULL DEFAULT 1;

ALTER TABLE public."tbCategoria"
    ADD COLUMN IF NOT EXISTS "Icone" character varying(32) NOT NULL DEFAULT 'outros';

COMMIT;

-- Verificacao posterior: deve retornar zero; categorias antigas ficam como Despesa/Outros.
SELECT COUNT(*) AS "CategoriasComClassificacaoInvalida"
FROM public."tbCategoria"
WHERE "TipoMovimentacao" NOT IN (1, 2)
   OR "Icone" NOT IN ('casa', 'saude', 'alimentacao', 'transporte', 'outros');
