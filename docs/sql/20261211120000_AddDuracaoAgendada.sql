-- Revisar antes de aplicar. Backfill estimado autorizado para dados locais descartáveis.
-- Não é idempotente. Exige a migration 20261024233033_AddPrecoAgendado aplicada.
START TRANSACTION;

ALTER TABLE "Agendamentos" ADD "DuracaoAgendadaMinutos" integer;

UPDATE "Agendamentos" AS a
SET "DuracaoAgendadaMinutos" = s."DuracaoMinuto"
FROM "Servicos" AS s
WHERE a."ServicoId" = s."Id";

ALTER TABLE "Agendamentos" ADD CONSTRAINT "CK_Agendamentos_DuracaoAgendadaValida"
CHECK ("DuracaoAgendadaMinutos" IS NULL OR "DuracaoAgendadaMinutos" BETWEEN 1 AND 480);

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261211120000_AddDuracaoAgendada', '10.0.5');

COMMIT;
