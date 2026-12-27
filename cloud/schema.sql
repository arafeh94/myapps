-- Names, addresses, device names and everything apps save are encrypted: see vault.js.
CREATE TABLE IF NOT EXISTS account_users (
  id          CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL PRIMARY KEY,
  google_hash BINARY(32)     NOT NULL UNIQUE,
  data_key    VARBINARY(100) NOT NULL, -- this person's key, locked with the master key
  profile     VARBINARY(2000) NOT NULL,
  used        BIGINT         NOT NULL DEFAULT 0,
  created_at  TIMESTAMP      NOT NULL DEFAULT CURRENT_TIMESTAMP,
  answering_pc CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NULL -- the PC that answers questions for the AI; db.js adds it to a table from before
);
CREATE TABLE IF NOT EXISTS account_devices (
  id          CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL PRIMARY KEY,
  user_id     CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  machine     BINARY(32)     NOT NULL, -- the same PC or phone signing in again is not a new device
  platform    VARCHAR(10) CHARACTER SET ascii NOT NULL,
  about       VARBINARY(1000) NOT NULL,
  created_at  TIMESTAMP      NOT NULL DEFAULT CURRENT_TIMESTAMP,
  used_at     TIMESTAMP      NOT NULL DEFAULT CURRENT_TIMESTAMP,
  UNIQUE KEY account_devices_machine (user_id, machine),
  CONSTRAINT account_devices_user FOREIGN KEY (user_id) REFERENCES account_users (id) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS account_keys (
  hash         BINARY(32)    NOT NULL PRIMARY KEY, -- only the hash: the key itself is on the device
  user_id      CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  device_id    CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  package_name VARCHAR(190) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  created_at   TIMESTAMP     NOT NULL DEFAULT CURRENT_TIMESTAMP,
  UNIQUE KEY account_keys_app (device_id, package_name),
  KEY account_keys_user (user_id, package_name),
  CONSTRAINT account_keys_device FOREIGN KEY (device_id) REFERENCES account_devices (id) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS sync_spaces (
  user_id      CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  package_name VARCHAR(190) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  epoch        CHAR(16) CHARACTER SET ascii COLLATE ascii_bin NOT NULL, -- new when the app's data was removed and it starts again
  last         BIGINT        NOT NULL DEFAULT 0,
  used         BIGINT        NOT NULL DEFAULT 0,
  PRIMARY KEY (user_id, package_name),
  CONSTRAINT sync_spaces_user FOREIGN KEY (user_id) REFERENCES account_users (id) ON DELETE CASCADE
);
CREATE TABLE IF NOT EXISTS sync_items (
  user_id      CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  package_name VARCHAR(190) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  item_id      VARCHAR(100) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  seq          BIGINT        NOT NULL,
  changed_at   BIGINT        NOT NULL, -- milliseconds, from the device
  device_id    CHAR(32) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  size         INT           NOT NULL,
  data         MEDIUMBLOB    NULL,     -- NULL: deleted
  PRIMARY KEY (user_id, package_name, item_id),
  UNIQUE KEY sync_items_seq (user_id, package_name, seq),
  CONSTRAINT sync_items_space FOREIGN KEY (user_id, package_name) REFERENCES sync_spaces (user_id, package_name) ON DELETE CASCADE
);
