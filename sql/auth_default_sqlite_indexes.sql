-- SQLite only (optional): execute after auth_default.sql. Do not execute on MySQL.

CREATE INDEX IF NOT EXISTS `idx_bans_AccountId` ON `bans` (`AccountId`);
CREATE INDEX IF NOT EXISTS `idx_login_history_AccountId` ON `login_history` (`AccountId`);
CREATE INDEX IF NOT EXISTS `idx_nickname_history_AccountId` ON `nickname_history` (`AccountId`);
