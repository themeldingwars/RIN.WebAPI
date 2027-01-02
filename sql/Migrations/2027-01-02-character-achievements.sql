--
-- Achievements.
--
-- CharacterAchievements: what a character completed, and when.
-- CharacterAchievementCounters: the progress towards them, e.g. how many enemies of a kind were killed.
--
-- Safe to run against an existing database, and safe to run twice.

BEGIN;

CREATE TABLE IF NOT EXISTS webapi."CharacterAchievements" (
    character_guid bigint NOT NULL,
    achievement_id integer NOT NULL,
    completed_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT "CharacterAchievements_pkey" PRIMARY KEY (character_guid, achievement_id),
    CONSTRAINT character_achievements_character_guid_fkey FOREIGN KEY (character_guid) REFERENCES webapi."Characters"(character_guid) ON DELETE CASCADE
);

ALTER TABLE webapi."CharacterAchievements" OWNER TO tmwadmin;

CREATE TABLE IF NOT EXISTS webapi."CharacterAchievementCounters" (
    character_guid bigint NOT NULL,
    counter text NOT NULL,
    value bigint NOT NULL,
    CONSTRAINT "CharacterAchievementCounters_pkey" PRIMARY KEY (character_guid, counter),
    CONSTRAINT character_achievement_counters_character_guid_fkey FOREIGN KEY (character_guid) REFERENCES webapi."Characters"(character_guid) ON DELETE CASCADE
);

ALTER TABLE webapi."CharacterAchievementCounters" OWNER TO tmwadmin;

COMMIT;
