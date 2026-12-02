BEGIN;

INSERT INTO webapi."NewCharacterTemplateLoadoutVisuals" (template_id, template_loadout_id, config_id, visuals)
SELECT t.template_id, t.template_loadout_id, 0,
       jsonb_build_array(
           jsonb_build_object('visualType', 9, 'itemSdbId', coalesce(nullif(b.default_fullbody_palette_id, 0),
                (SELECT p.id
                 FROM sdb."dbvisualrecords::WarpaintPalette" p
                 JOIN sdb."dbvisualrecords::WarpaintPalette" a ON a.id = b.default_armor_palette_id
                 JOIN sdb."dbvisualrecords::WarpaintPalette" s ON s.id = b.default_bodysuit_palette_id
                 JOIN sdb."dbvisualrecords::WarpaintPalette" g ON g.id = b.default_glow_palette_id
                 WHERE p.type_flags & 16 <> 0
                   AND (p.color1_highlight, p.color1_shadow, p.color2_highlight, p.color2_shadow, p.color3_highlight, p.color3_shadow)
                     = (a.color1_highlight, a.color1_shadow, a.color2_highlight, a.color2_shadow, a.color3_highlight, a.color3_shadow)
                   AND (p.color4_highlight, p.color4_shadow, p.color5_highlight, p.color5_shadow)
                     = (s.color1_highlight, s.color1_shadow, s.color2_highlight, s.color2_shadow)
                   AND (p.color6_highlight, p.color6_shadow, p.color7_highlight, p.color7_shadow)
                     = (g.color1_highlight, g.color1_shadow, g.color2_highlight, g.color2_shadow)
                 ORDER BY p.id
                 LIMIT 1),
                (SELECT a.id
                 FROM sdb."dbvisualrecords::WarpaintPalette" a
                 WHERE a.id = b.default_armor_palette_id
                   AND a.type_flags & 16 <> 0),
                77221), 'data1', 0, 'data2', 0, 'transform', '[]'::jsonb))
FROM webapi."NewCharacterTemplateLoadouts" t
LEFT JOIN sdb."dbitems::Battleframe" b ON b.id = t.chassis_id
ON CONFLICT DO NOTHING;

INSERT INTO webapi."CharacterLoadoutVisuals" (loadout_id, config_id, visuals)
SELECT l.loadout_id, 0,
       jsonb_build_array(
           jsonb_build_object('visualType', 9, 'itemSdbId', coalesce(nullif(b.default_fullbody_palette_id, 0),
                (SELECT p.id
                 FROM sdb."dbvisualrecords::WarpaintPalette" p
                 JOIN sdb."dbvisualrecords::WarpaintPalette" a ON a.id = b.default_armor_palette_id
                 JOIN sdb."dbvisualrecords::WarpaintPalette" s ON s.id = b.default_bodysuit_palette_id
                 JOIN sdb."dbvisualrecords::WarpaintPalette" g ON g.id = b.default_glow_palette_id
                 WHERE p.type_flags & 16 <> 0
                   AND (p.color1_highlight, p.color1_shadow, p.color2_highlight, p.color2_shadow, p.color3_highlight, p.color3_shadow)
                     = (a.color1_highlight, a.color1_shadow, a.color2_highlight, a.color2_shadow, a.color3_highlight, a.color3_shadow)
                   AND (p.color4_highlight, p.color4_shadow, p.color5_highlight, p.color5_shadow)
                     = (s.color1_highlight, s.color1_shadow, s.color2_highlight, s.color2_shadow)
                   AND (p.color6_highlight, p.color6_shadow, p.color7_highlight, p.color7_shadow)
                     = (g.color1_highlight, g.color1_shadow, g.color2_highlight, g.color2_shadow)
                 ORDER BY p.id
                 LIMIT 1),
                (SELECT a.id
                 FROM sdb."dbvisualrecords::WarpaintPalette" a
                 WHERE a.id = b.default_armor_palette_id
                   AND a.type_flags & 16 <> 0),
                77221), 'data1', 0, 'data2', 0, 'transform', '[]'::jsonb))
FROM webapi."CharacterLoadouts" l
LEFT JOIN sdb."dbitems::Battleframe" b ON b.id = l.chassis_id
ON CONFLICT DO NOTHING;

COMMIT;
