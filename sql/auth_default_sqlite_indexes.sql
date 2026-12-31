-- Solo SQLite (opcional): ejecutar despues de auth_default.sql. No ejecutar en MySQL.

CREATE INDEX IF NOT EXISTS `idx_bans_AccountId` ON `bans` (`AccountId`);
CREATE INDEX IF NOT EXISTS `idx_login_history_AccountId` ON `login_history` (`AccountId`);
CREATE INDEX IF NOT EXISTS `idx_nickname_history_AccountId` ON `nickname_history` (`AccountId`);
