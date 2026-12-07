START TRANSACTION;

-- Apply to the Lims database used for standards and permissions. No Planning connection is used.
-- Includes AddChemicalSupplies and AddChemicalSupplyLaboratory; this transaction is safe to run again.
DO $preflight$
BEGIN
    IF to_regclass('"__EFMigrationsHistory"') IS NULL OR to_regclass('permission_catalog') IS NULL OR to_regclass('usuarios') IS NULL THEN
        RAISE EXCEPTION 'Missing LIMS identity, permissions or EF migration history. Use the existing server migration procedure first.';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261013060720_AddIndividualPermissions') THEN
        RAISE EXCEPTION 'The AddIndividualPermissions migration must already be installed.';
    END IF;
    IF EXISTS (SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261201214711_AddChemicalSupplies') THEN
        IF to_regclass('chemical_supplies') IS NULL OR to_regclass('chemical_supply_history') IS NULL THEN
            RAISE EXCEPTION 'Chemical supplies migration history disagrees with the schema. Resolve the schema before continuing.';
        END IF;
    ELSIF to_regclass('chemical_supplies') IS NOT NULL OR to_regclass('chemical_supply_history') IS NOT NULL THEN
        RAISE EXCEPTION 'Chemical supplies tables already exist without their migration record. No changes applied.';
    END IF;
END $preflight$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261201214711_AddChemicalSupplies') THEN
    CREATE TABLE chemical_supplies (
        "Id" uuid NOT NULL,
        "Version" uuid NOT NULL,
        "MethodName" character varying(200) NOT NULL,
        "ReagentName" character varying(300) NOT NULL,
        "CasNumber" character varying(60),
        "Manufacturer" character varying(200) NOT NULL,
        "ProductCode" character varying(100),
        "LotNumber" character varying(100) NOT NULL,
        "PurityGrade" character varying(100),
        "Concentration" character varying(150),
        "ReceivedDate" date NOT NULL,
        "OpenedDate" date,
        "ManufacturerExpiryDate" date,
        "AfterOpeningExpiryDate" date,
        "ReceivedQuantity" numeric(18,6) NOT NULL,
        "AvailableQuantity" numeric(18,6) NOT NULL,
        "Unit" character varying(30) NOT NULL,
        "StorageConditions" character varying(500),
        "StorageLocation" character varying(200),
        "Status" character varying(30) NOT NULL,
        "Responsible" character varying(200) NOT NULL,
        "Notes" character varying(4000),
        "ReplacedById" uuid,
        "IsDeleted" boolean NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_chemical_supplies" PRIMARY KEY ("Id"),
        CONSTRAINT ck_chemical_supplies_quantity CHECK ("ReceivedQuantity" > 0 AND "AvailableQuantity" >= 0 AND "AvailableQuantity" <= "ReceivedQuantity"),
        CONSTRAINT ck_chemical_supplies_replacement CHECK ("ReplacedById" IS NULL OR ("ReplacedById" <> "Id" AND "Status" = 'Descartado')),
        CONSTRAINT ck_chemical_supplies_status CHECK ("Status" IN ('Disponible','Cuarentena','Agotado','Vencido','Descartado') AND ("Status" <> 'Agotado' OR "AvailableQuantity" = 0)),
        CONSTRAINT "FK_chemical_supplies_chemical_supplies_ReplacedById" FOREIGN KEY ("ReplacedById") REFERENCES chemical_supplies ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261201214711_AddChemicalSupplies') THEN
    CREATE TABLE chemical_supply_history (
        "Id" uuid NOT NULL,
        "SupplyId" uuid NOT NULL,
        "Action" character varying(30) NOT NULL,
        "ActorUserId" integer NOT NULL,
        "At" timestamp with time zone NOT NULL,
        "Reason" character varying(1200),
        "BeforeJson" text,
        "AfterJson" text NOT NULL,
        CONSTRAINT "PK_chemical_supply_history" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_chemical_supply_history_chemical_supplies_SupplyId" FOREIGN KEY ("SupplyId") REFERENCES chemical_supplies ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_chemical_supply_history_usuarios_ActorUserId" FOREIGN KEY ("ActorUserId") REFERENCES usuarios (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261201214711_AddChemicalSupplies') THEN
    INSERT INTO permission_catalog (permission_code)
    VALUES ('chemical_supplies.create');
    INSERT INTO permission_catalog (permission_code)
    VALUES ('chemical_supplies.delete');
    INSERT INTO permission_catalog (permission_code)
    VALUES ('chemical_supplies.edit');
    INSERT INTO permission_catalog (permission_code)
    VALUES ('chemical_supplies.replace');
    INSERT INTO permission_catalog (permission_code)
    VALUES ('chemical_supplies.view');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261201214711_AddChemicalSupplies') THEN
    CREATE INDEX "IX_chemical_supplies_IsDeleted_CreatedAt" ON chemical_supplies ("IsDeleted", "CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261201214711_AddChemicalSupplies') THEN
    CREATE INDEX "IX_chemical_supplies_LotNumber" ON chemical_supplies ("LotNumber");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261201214711_AddChemicalSupplies') THEN
    CREATE INDEX "IX_chemical_supplies_ReagentName" ON chemical_supplies ("ReagentName");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261201214711_AddChemicalSupplies') THEN
    CREATE INDEX "IX_chemical_supplies_ReplacedById" ON chemical_supplies ("ReplacedById");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261201214711_AddChemicalSupplies') THEN
    CREATE INDEX "IX_chemical_supply_history_ActorUserId" ON chemical_supply_history ("ActorUserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261201214711_AddChemicalSupplies') THEN
    CREATE INDEX "IX_chemical_supply_history_SupplyId_At" ON chemical_supply_history ("SupplyId", "At");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261201214711_AddChemicalSupplies') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261201214711_AddChemicalSupplies', '10.0.10');
    END IF;
END $EF$;
DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261207204701_AddChemicalSupplyLaboratory') THEN
        ALTER TABLE chemical_supplies ADD "Laboratory" character varying(60);
        INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
        VALUES ('20261207204701_AddChemicalSupplyLaboratory', '10.0.10');
    END IF;
END $EF$;
COMMIT;

