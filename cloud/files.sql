-- Files: see files.js and docs/files.md. Apart from schema.sql, so accounts and sync also start when these can't be made.
CREATE TABLE IF NOT EXISTS files_items (
  user_id      CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  package_name VARCHAR(190) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  file_id      CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, -- the app made it
  disk         CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL UNIQUE, -- its name on the disk, never told
  size         BIGINT        NOT NULL,
  received     BIGINT        NOT NULL DEFAULT 0, -- what is safely on the disk
  days         TINYINT       NOT NULL,
  done         TINYINT       NOT NULL DEFAULT 0,
  made         BIGINT        NOT NULL, -- times are milliseconds of the server's clock
  ends         BIGINT        NOT NULL,
  secret       VARBINARY(500) NOT NULL, -- its own key and its type, locked with the person's key
  PRIMARY KEY (user_id, package_name, file_id),
  KEY files_items_ends (ends),
  CONSTRAINT files_items_user FOREIGN KEY (user_id) REFERENCES account_users (id) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS files_days (
  user_id      CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL PRIMARY KEY,
  sent         BIGINT        NOT NULL, -- on that day, in bytes
  got          BIGINT        NOT NULL,
  day          INT           NOT NULL, -- days since 1970
  CONSTRAINT files_days_user FOREIGN KEY (user_id) REFERENCES account_users (id) ON DELETE CASCADE
);
