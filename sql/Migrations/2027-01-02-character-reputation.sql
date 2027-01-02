--
-- Faction reputation.
--
-- CharacterReputation: a character's standing with the factions it changed with. A faction without a row is at its
-- starting value.
--
-- Safe to run against an existing database, and safe to run twice.

BEGIN;

CREATE TABLE IF NOT EXISTS webapi."CharacterReputation" (
    character_guid bigint NOT NULL,
    faction_id integer NOT NULL,
    points integer NOT NULL,
    CONSTRAINT "CharacterReputation_pkey" PRIMARY KEY (character_guid, faction_id),
    CONSTRAINT character_reputation_character_guid_fkey FOREIGN KEY (character_guid) REFERENCES webapi."Characters"(character_guid) ON DELETE CASCADE
);

ALTER TABLE webapi."CharacterReputation" OWNER TO tmwadmin;

COMMIT;
