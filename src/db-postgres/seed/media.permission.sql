-- on every deploy rather than only into an empty table, so a permission added here
-- later arrives, and so does better wording
INSERT INTO media.permission (code, label, description, sort_order) VALUES
    ('category:create',     'Create categories',       'Create categories, upload to them, and manage and share what they own',    10),
    ('category:contribute', 'Add to the library',      'Add photos and videos to library categories they can see, once approved',  20),
    ('category:publish',    'Publish categories',      'Share their own categories with a site group without review',              30),
    ('category:edit',       'Edit the library',        'Edit library categories: name, date, teaser and their media',              40),
    ('category:share',      'Share the library',       'Change which groups can see library categories and photos',                50),
    ('category:delete',     'Delete from the library', 'Move library categories or media to the trash',                            60),
    ('gps:edit',            'Edit GPS',                'Set and clear GPS overrides on library media',                             70),
    ('place:edit',          'Edit places',             'Change the place tree, place covers and landmark types',                   80),
    ('comment:moderate',    'Moderate comments',       'Remove other people''s comments on library media',                         90),
    ('user:manage',         'Manage users',            'Approve, invite and disable users, and choose their groups and roles',    100)
ON CONFLICT (code) DO UPDATE
SET label = EXCLUDED.label,
    description = EXCLUDED.description,
    sort_order = EXCLUDED.sort_order;
