-- MODIFICA ESQUEMA. ConnectionStrings:Lims; revisar primero preflight-user-administration.sql.
START TRANSACTION;
SET LOCAL search_path = public, pg_temp;
SET LOCAL lock_timeout = '15s';
SELECT pg_advisory_xact_lock(hashtext('lims.user-administration.install'));
DO $guard$
BEGIN
  IF current_setting('server_version_num')::integer < 150000 THEN
    RAISE EXCEPTION 'Se requiere PostgreSQL 15 o posterior.';
  END IF;
  IF to_regclass('usuarios') IS NULL OR to_regclass('roles') IS NULL
     OR to_regclass('departamentos') IS NULL OR to_regclass('usuarios_permisos') IS NULL
     OR to_regclass('auth_sessions') IS NULL OR to_regclass('auth_refresh_tokens') IS NULL
     OR to_regclass('"__EFMigrationsHistory"') IS NULL THEN
    RAISE EXCEPTION 'Base incorrecta o identidad/autenticacion incompleta. Ejecute el preflight en ConnectionStrings:Lims.';
  END IF;
  IF to_regclass('user_administration_audit') IS NOT NULL OR EXISTS (
      SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261216170655_AddUserAdministrationAudit') THEN
    RAISE EXCEPTION 'La gestion de usuarios ya esta instalada o tiene una instalacion parcial. Revise el preflight.';
  END IF;
END
$guard$;
CREATE TABLE user_administration_audit (
    id uuid NOT NULL,
    user_id integer NOT NULL,
    actor_user_id integer NOT NULL,
    action character varying(40) NOT NULL,
    changed_at timestamp with time zone NOT NULL,
    before_state text,
    after_state text NOT NULL,
    password_changed boolean NOT NULL,
    CONSTRAINT "PK_user_administration_audit" PRIMARY KEY (id),
    CONSTRAINT "FK_user_administration_audit_usuarios_actor_user_id" FOREIGN KEY (actor_user_id) REFERENCES usuarios (id) ON DELETE RESTRICT,
    CONSTRAINT "FK_user_administration_audit_usuarios_user_id" FOREIGN KEY (user_id) REFERENCES usuarios (id) ON DELETE RESTRICT
);

CREATE INDEX "IX_user_administration_audit_actor_user_id" ON user_administration_audit (actor_user_id);

CREATE INDEX "IX_user_administration_audit_user_id_changed_at" ON user_administration_audit (user_id, changed_at);

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261216170655_AddUserAdministrationAudit', '10.0.10');

COMMIT;

