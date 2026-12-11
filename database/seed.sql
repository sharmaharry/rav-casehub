-- =====================================================================
-- CaseHub - demo seed data (run after schema.sql)
-- Creates one organisation, one location, standard access roles, a dev
-- admin user and two example case types to show the configurable model.
-- =====================================================================
USE casehub;

SET @org   = '11111111-0000-0000-0000-000000000001';
SET @loc   = '22222222-0000-0000-0000-000000000001';
SET @admin = '33333333-0000-0000-0000-000000000001';

INSERT INTO organizations (id, name) VALUES (@org, 'Demo Organisation');
INSERT INTO locations (id, organization_id, name, case_ref_prefix) VALUES (@loc, @org, 'Sheffield', 'SHF');
INSERT INTO case_reference_counters (location_id, next_value) VALUES (@loc, 1);

-- Access roles --------------------------------------------------------
SET @r_admin  = '44444444-0000-0000-0000-000000000001';
SET @r_worker = '44444444-0000-0000-0000-000000000002';
SET @r_viewer = '44444444-0000-0000-0000-000000000003';

INSERT INTO access_roles (id, organization_id, name, description, is_system) VALUES
 (@r_admin,  @org, 'Administrator', 'Full access including configuration and users', 1),
 (@r_worker, @org, 'Caseworker',    'Manage people, cases, arrangements, notes and documents', 1),
 (@r_viewer, @org, 'Read only',     'View records only', 1);

INSERT INTO access_role_permissions (access_role_id, permission)
SELECT @r_admin, p FROM JSON_TABLE('["directory.view","directory.edit","cases.view","cases.edit","cases.close","arrangements.edit","requirements.complete","requirements.exempt","notes.view","notes.edit","notes.approve","documents.view","documents.upload","volunteers.view","volunteers.edit","config.manage","users.manage","audit.view"]',
     '$[*]' COLUMNS (p VARCHAR(100) PATH '$')) j;

INSERT INTO access_role_permissions (access_role_id, permission)
SELECT @r_worker, p FROM JSON_TABLE('["directory.view","directory.edit","cases.view","cases.edit","arrangements.edit","requirements.complete","notes.view","notes.edit","documents.view","documents.upload","volunteers.view","volunteers.edit"]',
     '$[*]' COLUMNS (p VARCHAR(100) PATH '$')) j;

INSERT INTO access_role_permissions (access_role_id, permission)
SELECT @r_viewer, p FROM JSON_TABLE('["directory.view","cases.view","notes.view","documents.view","volunteers.view"]',
     '$[*]' COLUMNS (p VARCHAR(100) PATH '$')) j;

-- Development admin user (matches Authentication:Development:Subject in appsettings.Development.json)
INSERT INTO users (id, organization_id, external_subject, email, display_name)
VALUES (@admin, @org, 'dev-admin', 'admin@example.org', 'Dev Admin');
INSERT INTO user_location_roles (user_id, location_id, access_role_id) VALUES (@admin, @loc, @r_admin);

-- Requirement definitions --------------------------------------------
SET @q_consent  = '55555555-0000-0000-0000-000000000001';
SET @q_assess   = '55555555-0000-0000-0000-000000000002';
SET @q_plan     = '55555555-0000-0000-0000-000000000003';
SET @q_review   = '55555555-0000-0000-0000-000000000004';
SET @q_exit     = '55555555-0000-0000-0000-000000000005';
SET @q_dbs      = '55555555-0000-0000-0000-000000000006';
SET @q_refs     = '55555555-0000-0000-0000-000000000007';
SET @q_training = '55555555-0000-0000-0000-000000000008';
SET @q_appform  = '55555555-0000-0000-0000-000000000009';
SET @q_homevis  = '55555555-0000-0000-0000-000000000010';
SET @q_checkin  = '55555555-0000-0000-0000-000000000011';
SET @q_triage   = '55555555-0000-0000-0000-000000000012';
SET @q_evidence = '55555555-0000-0000-0000-000000000013';
SET @q_decision = '55555555-0000-0000-0000-000000000014';

INSERT INTO requirement_definitions (id, location_id, name, description, requires_document, requires_note, validity_days) VALUES
 (@q_consent,  @loc, 'Signed consent form',          'Consent to share information',            1, 0, NULL),
 (@q_assess,   @loc, 'Needs assessment',             'Initial assessment of needs',             0, 1, NULL),
 (@q_plan,     @loc, 'Support plan agreed',          'Written plan agreed with the family',     1, 0, NULL),
 (@q_review,   @loc, 'Case review meeting',          'Review progress against the plan',        0, 1, NULL),
 (@q_exit,     @loc, 'Exit interview',               'Close-out conversation',                  0, 1, NULL),
 (@q_dbs,      @loc, 'Enhanced DBS check',           'Criminal records check',                  1, 0, 1095),
 (@q_refs,     @loc, 'Two references',               'Character references received',           1, 0, NULL),
 (@q_training, @loc, 'Safeguarding training',        'Mandatory training',                      0, 0, 365),
 (@q_appform,  @loc, 'Volunteer application form',   'Completed application',                   1, 0, NULL),
 (@q_homevis,  @loc, 'Home visit',                   'Home suitability visit',                  0, 1, NULL),
 (@q_checkin,  @loc, 'Weekly check-in',              'Contact with family during arrangement',  0, 1, NULL),
 (@q_triage,   @loc, 'Triage decision recorded',     'Initial risk triage',                     0, 1, NULL),
 (@q_evidence, @loc, 'Evidence bundle compiled',     'All evidence gathered',                   1, 0, NULL),
 (@q_decision, @loc, 'Decision letter issued',       'Outcome communicated',                    1, 0, NULL);

-- Volunteer roles ------------------------------------------------------
SET @vr_host  = '66666666-0000-0000-0000-000000000001';
SET @vr_coach = '66666666-0000-0000-0000-000000000002';
INSERT INTO volunteer_roles (id, location_id, name, scope, description) VALUES
 (@vr_host,  @loc, 'Host Family',  'Household', 'Provides short-term hosting'),
 (@vr_coach, @loc, 'Family Coach', 'Person',    'Mentors the referred family');

INSERT INTO volunteer_role_requirements (id, volunteer_role_id, requirement_definition_id, stage) VALUES
 (UUID(), @vr_host,  @q_appform,  'Application'),
 (UUID(), @vr_host,  @q_homevis,  'Approval'),
 (UUID(), @vr_host,  @q_dbs,      'Approval'),
 (UUID(), @vr_host,  @q_refs,     'Approval'),
 (UUID(), @vr_host,  @q_training, 'Onboarding'),
 (UUID(), @vr_coach, @q_appform,  'Application'),
 (UUID(), @vr_coach, @q_dbs,      'Approval'),
 (UUID(), @vr_coach, @q_training, 'Onboarding');

-- Case type 1: Family Support ------------------------------------------
SET @ct_fs = '77777777-0000-0000-0000-000000000001';
SET @st_ref = '88888888-0000-0000-0000-000000000001';
SET @st_ass = '88888888-0000-0000-0000-000000000002';
SET @st_sup = '88888888-0000-0000-0000-000000000003';
SET @st_rev = '88888888-0000-0000-0000-000000000004';

INSERT INTO case_types (id, location_id, name, description, subject_kind) VALUES
 (@ct_fs, @loc, 'Family Support', 'Volunteer-led support for families', 'Household');
INSERT INTO case_stages (id, case_type_id, name, sort_order, sla_days) VALUES
 (@st_ref, @ct_fs, 'Referral',   1, 5),
 (@st_ass, @ct_fs, 'Assessment', 2, 14),
 (@st_sup, @ct_fs, 'Support',    3, NULL),
 (@st_rev, @ct_fs, 'Review',     4, 10);
INSERT INTO case_type_requirements (id, case_type_id, requirement_definition_id, phase, stage_id) VALUES
 (UUID(), @ct_fs, @q_consent, 'Intake',   NULL),
 (UUID(), @ct_fs, @q_assess,  'Stage',    @st_ass),
 (UUID(), @ct_fs, @q_plan,    'Stage',    @st_ass),
 (UUID(), @ct_fs, @q_review,  'Stage',    @st_rev),
 (UUID(), @ct_fs, @q_exit,    'Closeout', NULL);
INSERT INTO case_close_reasons (id, case_type_id, name) VALUES
 (UUID(), @ct_fs, 'Goals met'), (UUID(), @ct_fs, 'Family withdrew'), (UUID(), @ct_fs, 'Referred elsewhere');

SET @at_host  = '99999999-0000-0000-0000-000000000001';
SET @at_coach = '99999999-0000-0000-0000-000000000002';
INSERT INTO arrangement_types (id, case_type_id, name, description) VALUES
 (@at_host,  @ct_fs, 'Respite hosting', 'Children stay with a host family'),
 (@at_coach, @ct_fs, 'Family coaching', 'Regular mentoring for parents');
INSERT INTO arrangement_functions (id, arrangement_type_id, name, min_count, max_count, eligible_role_id) VALUES
 (UUID(), @at_host,  'Host Family',  1, 1,    @vr_host),
 (UUID(), @at_host,  'Family Coach', 1, 2,    @vr_coach),
 (UUID(), @at_coach, 'Family Coach', 1, 1,    @vr_coach);
INSERT INTO arrangement_type_requirements (id, arrangement_type_id, requirement_definition_id, phase, recurrence_days) VALUES
 (UUID(), @at_host,  @q_plan,    'Setup',      NULL),
 (UUID(), @at_host,  @q_checkin, 'Monitoring', 7),
 (UUID(), @at_host,  @q_exit,    'Closeout',   NULL),
 (UUID(), @at_coach, @q_checkin, 'Monitoring', 14);

-- Case type 2: Safeguarding Investigation (shows a non-family workflow) ---
SET @ct_inv = '77777777-0000-0000-0000-000000000002';
SET @st_tri = '88888888-0000-0000-0000-000000000011';
SET @st_inv = '88888888-0000-0000-0000-000000000012';
SET @st_dec = '88888888-0000-0000-0000-000000000013';
INSERT INTO case_types (id, location_id, name, description, subject_kind) VALUES
 (@ct_inv, @loc, 'Safeguarding Investigation', 'Concern raised about an individual', 'Person');
INSERT INTO case_stages (id, case_type_id, name, sort_order, sla_days) VALUES
 (@st_tri, @ct_inv, 'Triage',        1, 3),
 (@st_inv, @ct_inv, 'Investigation', 2, 60),
 (@st_dec, @ct_inv, 'Decision',      3, 14);
INSERT INTO case_type_requirements (id, case_type_id, requirement_definition_id, phase, stage_id) VALUES
 (UUID(), @ct_inv, @q_triage,   'Stage',    @st_tri),
 (UUID(), @ct_inv, @q_evidence, 'Stage',    @st_inv),
 (UUID(), @ct_inv, @q_decision, 'Closeout', NULL);
INSERT INTO case_close_reasons (id, case_type_id, name) VALUES
 (UUID(), @ct_inv, 'No further action'), (UUID(), @ct_inv, 'Concern upheld'), (UUID(), @ct_inv, 'Referred to police');

-- Custom fields ---------------------------------------------------------
INSERT INTO custom_field_definitions (id, location_id, entity_type, name, field_type, options_json, sort_order) VALUES
 (UUID(), @loc, 'Household', 'Referral source', 'Choice', JSON_ARRAY('School','GP','Social services','Self-referral'), 1),
 (UUID(), @loc, 'Person',    'Preferred language', 'Text', NULL, 1);

-- Sample family & open case ----------------------------------------------
SET @p1 = 'aaaaaaaa-0000-0000-0000-000000000001';
SET @p2 = 'aaaaaaaa-0000-0000-0000-000000000002';
SET @h1 = 'bbbbbbbb-0000-0000-0000-000000000001';
SET @c1 = 'cccccccc-0000-0000-0000-000000000001';
INSERT INTO people (id, location_id, first_name, last_name, date_of_birth, created_by) VALUES
 (@p1, @loc, 'Sarah', 'Ahmed', '1988-04-12', @admin),
 (@p2, @loc, 'Leo',   'Ahmed', '2017-09-30', @admin);
INSERT INTO households (id, location_id, name, primary_contact_person_id, created_by) VALUES
 (@h1, @loc, 'Ahmed family', @p1, @admin);
INSERT INTO household_members (household_id, person_id, member_type) VALUES (@h1, @p1, 'Adult'), (@h1, @p2, 'Child');
INSERT INTO person_relationships (id, person_id, related_person_id, relationship_type, has_legal_custody, can_consent)
VALUES (UUID(), @p1, @p2, 'Parent', 1, 1);
INSERT INTO phone_numbers (id, person_id, number, is_preferred) VALUES (UUID(), @p1, '07700 900123', 1);
INSERT INTO email_addresses (id, person_id, address, is_preferred) VALUES (UUID(), @p1, 'sarah@example.org', 1);

INSERT INTO cases (id, location_id, case_type_id, reference, household_id, current_stage_id, summary, assigned_user_id, created_by)
VALUES (@c1, @loc, @ct_fs, 'SHF-000001', @h1, @st_ref, 'Referred by school for respite support', @admin, @admin);
INSERT INTO case_stage_history (id, case_id, from_stage_id, to_stage_id, changed_by, comment)
VALUES (UUID(), @c1, NULL, @st_ref, @admin, 'Case opened');
UPDATE case_reference_counters SET next_value = 2 WHERE location_id = @loc;
