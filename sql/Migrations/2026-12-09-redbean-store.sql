--
-- The Red Bean store: what was bought, and the wishlist.
--
-- StorePurchases: one row per purchase. amount is what it cost in red beans, quantity how many of sdb_id it
-- handed out. product_id and price_id are the store catalog's, sdb_type and sdb_id what they stood for when bought.
--
-- StoreWishlist: the products a character marked, keyed like the catalog marks them, by sdb_type and sdb_id.
--
-- Safe to run twice.

BEGIN;

CREATE TABLE IF NOT EXISTS webapi."StorePurchases" (
    id bigint GENERATED ALWAYS AS IDENTITY,
    account_id bigint NOT NULL,
    character_guid bigint NOT NULL,
    product_id integer NOT NULL,
    price_id integer NOT NULL,
    sdb_type text NOT NULL,
    sdb_id integer NOT NULL,
    quantity integer NOT NULL,
    amount integer NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT "StorePurchases_pkey" PRIMARY KEY (id),
    CONSTRAINT "StorePurchases_quantity" CHECK ((quantity > 0)),
    CONSTRAINT "StorePurchases_amount" CHECK ((amount >= 0)),
    CONSTRAINT store_purchases_character_guid_fkey FOREIGN KEY (character_guid) REFERENCES webapi."Characters"(character_guid) ON DELETE CASCADE
);

ALTER TABLE webapi."StorePurchases" OWNER TO tmwadmin;

CREATE INDEX IF NOT EXISTS idx_store_purchases_character ON webapi."StorePurchases" USING btree (character_guid, created_at);

CREATE TABLE IF NOT EXISTS webapi."StoreWishlist" (
    character_guid bigint NOT NULL,
    sdb_type text NOT NULL,
    sdb_id integer NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT "StoreWishlist_pkey" PRIMARY KEY (character_guid, sdb_type, sdb_id),
    CONSTRAINT store_wishlist_character_guid_fkey FOREIGN KEY (character_guid) REFERENCES webapi."Characters"(character_guid) ON DELETE CASCADE
);

ALTER TABLE webapi."StoreWishlist" OWNER TO tmwadmin;

COMMIT;
