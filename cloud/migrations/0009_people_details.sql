-- Optional details of a person in О/С: rank (звання), position (посада), section (секція) and mobile phone,
-- set in the web interface. Empty when not known.
ALTER TABLE people ADD COLUMN rank TEXT NOT NULL DEFAULT '';
ALTER TABLE people ADD COLUMN position TEXT NOT NULL DEFAULT '';
ALTER TABLE people ADD COLUMN section TEXT NOT NULL DEFAULT '';
ALTER TABLE people ADD COLUMN phone TEXT NOT NULL DEFAULT '';
