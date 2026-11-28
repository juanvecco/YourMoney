BEGIN;

CREATE TABLE IF NOT EXISTS "tbPluggyExpenseCategoryMapping" (
    "Id" uuid NOT NULL,
    "ProviderCategoryId" character varying(64) NOT NULL,
    "ProviderDescription" character varying(255) NOT NULL,
    "IdCategoria" uuid NULL,
    "RequiresConfirmation" boolean NOT NULL,
    "UsuarioId" character varying(450) NOT NULL,
    CONSTRAINT "PK_tbPluggyExpenseCategoryMapping" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_tbPluggyExpenseCategoryMapping_tbCategoria_IdCategoria"
        FOREIGN KEY ("IdCategoria")
        REFERENCES "tbCategoria" ("Id")
        ON DELETE SET NULL
);

CREATE INDEX IF NOT EXISTS "IX_tbPluggyExpenseCategoryMapping_IdCategoria"
    ON "tbPluggyExpenseCategoryMapping" ("IdCategoria");
CREATE INDEX IF NOT EXISTS "IX_tbPluggyExpenseCategoryMapping_UsuarioId"
    ON "tbPluggyExpenseCategoryMapping" ("UsuarioId");
CREATE UNIQUE INDEX IF NOT EXISTS "IX_tbPluggyExpenseCategoryMapping_UsuarioId_ProviderCategoryId"
    ON "tbPluggyExpenseCategoryMapping" ("UsuarioId", "ProviderCategoryId");

COMMIT;
