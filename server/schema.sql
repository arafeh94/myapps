-- The database is shared with other apps: every table here starts with playstore_.
CREATE TABLE IF NOT EXISTS playstore_apps (
  package_name VARCHAR(190) CHARACTER SET ascii COLLATE ascii_bin NOT NULL PRIMARY KEY,
  name         VARCHAR(80)  NOT NULL,
  tagline      VARCHAR(120) NOT NULL DEFAULT '',
  description  TEXT         NOT NULL,
  category     VARCHAR(20)  NOT NULL DEFAULT 'Tools',
  color        CHAR(7)      NOT NULL DEFAULT '#2B2F47',
  updated_at   TIMESTAMP    NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP
) DEFAULT CHARSET = utf8mb4;

CREATE TABLE IF NOT EXISTS playstore_releases (
  id           BIGINT       NOT NULL AUTO_INCREMENT PRIMARY KEY,
  package_name VARCHAR(190) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
  platform     VARCHAR(10)  CHARACTER SET ascii NOT NULL, -- android, windows
  version_code INT          NOT NULL,
  version_name VARCHAR(40)  NOT NULL,
  notes        TEXT         NOT NULL,
  file         VARCHAR(60)  CHARACTER SET ascii NOT NULL,
  size         BIGINT       NOT NULL,
  sha256       CHAR(64)     NOT NULL,
  cert_sha256  CHAR(64)     NOT NULL, -- who signed it
  min_os       INT          NOT NULL, -- Android API level, or Windows build number
  created_at   TIMESTAMP    NOT NULL DEFAULT CURRENT_TIMESTAMP,
  signed_text  TEXT         NULL, -- Windows only: what tools/publish.py signed, checked by the app before it installs
  signature    VARCHAR(1024) CHARACTER SET ascii NULL,
  may_text     TEXT         NULL, -- what the app may ask for, such as AI: signed too, and only for apps that declare it. See docs/ai.md
  may_signature VARCHAR(1024) CHARACTER SET ascii NULL,
  UNIQUE KEY playstore_releases_version (package_name, platform, version_code),
  CONSTRAINT playstore_releases_app FOREIGN KEY (package_name) REFERENCES playstore_apps (package_name)
) DEFAULT CHARSET = utf8mb4;
