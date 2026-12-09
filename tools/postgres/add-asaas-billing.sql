-- Billing data is isolated from users' financial transactions and identities.
-- Apply after a verified backup and before enabling a complete billing configuration.
-- No customer PII, card data, API keys, or raw webhook payloads are stored here.

CREATE TABLE IF NOT EXISTS "CobrancasAssinatura" (
    "Id" uuid NOT NULL,
    "UserId" character varying(450) NOT NULL,
    "OpenUserId" character varying(450),
    "ExternalReference" character varying(80) NOT NULL,
    "AsaasCheckoutId" character varying(80),
    "AsaasCustomerId" character varying(80),
    "AsaasSubscriptionId" character varying(80),
    "Status" character varying(32) NOT NULL,
    "PaymentStatus" character varying(32) NOT NULL,
    "PaymentMethod" character varying(24) NOT NULL,
    "Value" numeric(18,2) NOT NULL,
    "Currency" character varying(3) NOT NULL,
    "Cycle" character varying(20) NOT NULL,
    "NextDueAtUtc" timestamp with time zone,
    "AsaasPaymentId" character varying(80),
    "PaymentUrl" character varying(500),
    "PaymentDueAtUtc" timestamp with time zone,
    "CreatedAtUtc" timestamp with time zone NOT NULL,
    "UpdatedAtUtc" timestamp with time zone NOT NULL,
    "CancelRequestedAtUtc" timestamp with time zone,
    CONSTRAINT "PK_CobrancasAssinatura" PRIMARY KEY ("Id")
);

CREATE UNIQUE INDEX IF NOT EXISTS "IX_CobrancasAssinatura_ExternalReference"
    ON "CobrancasAssinatura" ("ExternalReference");
CREATE INDEX IF NOT EXISTS "IX_CobrancasAssinatura_UserId_CreatedAtUtc"
    ON "CobrancasAssinatura" ("UserId", "CreatedAtUtc");
CREATE UNIQUE INDEX IF NOT EXISTS "IX_CobrancasAssinatura_OpenUserId"
    ON "CobrancasAssinatura" ("OpenUserId")
    WHERE "OpenUserId" IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS "IX_CobrancasAssinatura_AsaasCheckoutId"
    ON "CobrancasAssinatura" ("AsaasCheckoutId")
    WHERE "AsaasCheckoutId" IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS "IX_CobrancasAssinatura_AsaasSubscriptionId"
    ON "CobrancasAssinatura" ("AsaasSubscriptionId")
    WHERE "AsaasSubscriptionId" IS NOT NULL;

CREATE TABLE IF NOT EXISTS "AsaasWebhookEvents" (
    "Id" uuid NOT NULL,
    "ProviderEventId" character varying(160) NOT NULL,
    "EventType" character varying(80) NOT NULL,
    "CheckoutId" character varying(80),
    "SubscriptionId" character varying(80),
    "PaymentId" character varying(80),
    "CustomerId" character varying(80),
    "ExternalReference" character varying(80),
    "ProviderStatus" character varying(40),
    "ProviderDueDate" character varying(32),
    "PaymentUrl" character varying(500),
    "ReceivedAtUtc" timestamp with time zone NOT NULL,
    "ProcessedAtUtc" timestamp with time zone,
    CONSTRAINT "PK_AsaasWebhookEvents" PRIMARY KEY ("Id")
);

CREATE UNIQUE INDEX IF NOT EXISTS "IX_AsaasWebhookEvents_ProviderEventId"
    ON "AsaasWebhookEvents" ("ProviderEventId");
CREATE INDEX IF NOT EXISTS "IX_AsaasWebhookEvents_CustomerId_ProcessedAtUtc"
    ON "AsaasWebhookEvents" ("CustomerId", "ProcessedAtUtc");
