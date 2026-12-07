-- Referencias opcionais para categorias de Receita no piloto PostgreSQL.
-- Executar depois de add-category-movement-type-and-icon.sql e de backup verificado.
-- Nao usar migrations EF Core SQL Server nem database update nesta base.
BEGIN;

ALTER TABLE public."tbReceita"
    ADD COLUMN IF NOT EXISTS "IdCategoria" uuid;

ALTER TABLE public."tbReceitaRecorrente"
    ADD COLUMN IF NOT EXISTS "IdCategoria" uuid;

CREATE INDEX IF NOT EXISTS "IX_Receita_IdCategoria"
    ON public."tbReceita" ("IdCategoria");

CREATE INDEX IF NOT EXISTS "IX_ReceitaRecorrente_IdCategoria"
    ON public."tbReceitaRecorrente" ("IdCategoria");

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'FK_tbReceita_tbCategoria_IdCategoria'
          AND conrelid = 'public."tbReceita"'::regclass
    ) THEN
        ALTER TABLE public."tbReceita"
            ADD CONSTRAINT "FK_tbReceita_tbCategoria_IdCategoria"
            FOREIGN KEY ("IdCategoria") REFERENCES public."tbCategoria" ("Id") ON DELETE SET NULL;
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'FK_tbReceitaRecorrente_tbCategoria_IdCategoria'
          AND conrelid = 'public."tbReceitaRecorrente"'::regclass
    ) THEN
        ALTER TABLE public."tbReceitaRecorrente"
            ADD CONSTRAINT "FK_tbReceitaRecorrente_tbCategoria_IdCategoria"
            FOREIGN KEY ("IdCategoria") REFERENCES public."tbCategoria" ("Id") ON DELETE SET NULL;
    END IF;
END $$;

COMMIT;

-- Verificacao: nenhum registro legado deve ser alterado para uma categoria.
SELECT
    (SELECT COUNT(*) FROM public."tbReceita" WHERE "IdCategoria" IS NOT NULL) AS "ReceitasComCategoria",
    (SELECT COUNT(*) FROM public."tbReceitaRecorrente" WHERE "IdCategoria" IS NOT NULL) AS "RecorrenciasComCategoria";
