-- landmark classes not worth showing, each with the landmark from the 2026-12-20
-- trial that justified it (see docs/landmarks.md).  matched against a landmark's
-- classes, their parents and grandparents; a landmark is hidden only when every
-- one of its classes is.
--
-- an upsert per row, so adding one is a redeploy.  removing one needs a DELETE
-- here as well - the rows are not rebuilt from scratch.
--
-- deliberately absent: organization (Q43229).  it sits within two levels of
-- museum, aquarium and library, and hid the Abbe Museum and the London Dungeon.
INSERT INTO media.landmark_hidden_class (wikidata_id, label, example)
VALUES
    ('Q4830453',  'business',                'London Marriott Hotel County Hall'),
    ('Q783794',   'company',                 'Ben & Bill''s Chocolate Emporium'),
    ('Q11707',    'restaurant',              'The River Café (Brooklyn)'),
    ('Q18534542', 'restaurant chain',        'Grimaldi''s Pizzeria'),
    ('Q27686',    'hotel',                   'Tower Hotel, London'),
    ('Q1190554',  'occurrence',              'Cuauhtémoc–Brooklyn Bridge collision'),
    ('Q55488',    'railway station',         'Westminster tube station'),
    ('Q928830',   'metro station',           'Fulton Ferry station'),
    ('Q10553309', 'legislative house',       'House of Commons of the United Kingdom'),
    ('Q2659904',  'government organization', 'National Lottery Heritage Fund')
ON CONFLICT (wikidata_id) DO UPDATE
    SET label = EXCLUDED.label,
        example = EXCLUDED.example;
