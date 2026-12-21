-- landmark classes that mean the landmark is gone, each with a landmark from the
-- dev library it catches (checked 2026-12-21).  matched against a landmark's
-- classes, their parents and grandparents; any one is enough.
--
-- wikidata keeps these in one tree - former entity > former geographical object
-- > former building or structure > former theater, former hospital and so on -
-- so the roots catch the specific classes within the two levels the rule walks.
-- destroyed building or structure and destroyed artwork are listed as well, as
-- they are the commonest and must not depend on the tree staying as it is.
--
-- an upsert per row, so adding one is a redeploy.  removing one needs a DELETE
-- here as well - the rows are not rebuilt from scratch.
INSERT INTO media.landmark_gone_class (wikidata_id, label, example)
VALUES
    ('Q15893266', 'former entity',                   'Little Syria, Manhattan'),
    ('Q96088545', 'former geographical object',      'Alhambra Theatre, London'),
    ('Q96084375', 'former building or structure',    'Alhambra Theatre, London'),
    ('Q19860854', 'destroyed building or structure', 'Alhambra Theatre, London'),
    ('Q21745157', 'destroyed artwork',               'Bent Propeller'),
    ('Q4140840',  'lost artwork',                    'Bent Propeller')
ON CONFLICT (wikidata_id) DO UPDATE
    SET label = EXCLUDED.label,
        example = EXCLUDED.example;
