--
-- Two-step login with an authenticator app.
--
-- TwoStep: an account's setup. The secret is encrypted with the web API's TwoStep:Key and the backup codes are hashed.
-- TrustedDevices: the PCs that gave a code, their cookies are encrypted too.
-- TwoStepTries: recent wrong codes, so a restart of the web API doesn't give fresh tries.
--
-- Run this before starting the new web API, the login reads TwoStep.
-- Safe to run against an existing database, and safe to run twice.

BEGIN;

CREATE TABLE IF NOT EXISTS webapi."TwoStep" (
    account_id bigint NOT NULL,
    secret bytea NOT NULL,
    enabled_at timestamp with time zone,
    last_step bigint DEFAULT 0 NOT NULL,
    backup_hashes bytea[] DEFAULT '{}'::bytea[] NOT NULL,
    CONSTRAINT "TwoStep_pkey" PRIMARY KEY (account_id),
    CONSTRAINT two_step_account_id_fkey FOREIGN KEY (account_id) REFERENCES webapi."Accounts"(account_id) ON DELETE CASCADE
);

ALTER TABLE webapi."TwoStep" OWNER TO tmwadmin;

COMMENT ON COLUMN webapi."TwoStep".enabled_at IS 'NULL while the setup is not confirmed with a first code, two-step is off until then.';
COMMENT ON COLUMN webapi."TwoStep".last_step IS 'The 30 second step of the last code that was used, a code works only once.';

CREATE TABLE IF NOT EXISTS webapi."TrustedDevices" (
    id bigint NOT NULL GENERATED ALWAYS AS IDENTITY,
    account_id bigint NOT NULL,
    cookie bytea NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    last_used_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT "TrustedDevices_pkey" PRIMARY KEY (id),
    CONSTRAINT trusted_devices_account_id_fkey FOREIGN KEY (account_id) REFERENCES webapi."Accounts"(account_id) ON DELETE CASCADE
);

ALTER TABLE webapi."TrustedDevices" OWNER TO tmwadmin;

CREATE INDEX IF NOT EXISTS idx_trusted_devices_account ON webapi."TrustedDevices" USING btree (account_id);

CREATE TABLE IF NOT EXISTS webapi."TwoStepTries" (
    account_id bigint NOT NULL,
    tries jsonb NOT NULL,
    expires_at timestamp with time zone NOT NULL,
    CONSTRAINT "TwoStepTries_pkey" PRIMARY KEY (account_id),
    CONSTRAINT two_step_tries_account_id_fkey FOREIGN KEY (account_id) REFERENCES webapi."Accounts"(account_id) ON DELETE CASCADE
);

ALTER TABLE webapi."TwoStepTries" OWNER TO tmwadmin;

COMMIT;
