-- =====================================================================
-- CaseHub - MySQL 8.0+ schema
-- Generic, configurable case management (multi-tenant).
--
-- Conventions
--   * Primary keys are GUIDs stored as CHAR(36) (EF Core / Pomelo default).
--   * All timestamps are UTC, DATETIME(6).
--   * Enumerations are VARCHAR + CHECK constraints (enforced on MySQL >= 8.0.16).
--   * "subject_type / subject_id" columns are polymorphic links
--     (Case, Arrangement, Person, Household, RoleApplication). They cannot carry
--     a foreign key, so the application layer validates them.
-- =====================================================================

SET NAMES utf8mb4;
SET FOREIGN_KEY_CHECKS = 0;

CREATE DATABASE IF NOT EXISTS casehub
  DEFAULT CHARACTER SET utf8mb4
  DEFAULT COLLATE utf8mb4_0900_ai_ci;
USE casehub;

-- ---------------------------------------------------------------------
-- 1. TENANCY
-- ---------------------------------------------------------------------
CREATE TABLE organizations (
  id            CHAR(36)     NOT NULL,
  name          VARCHAR(200) NOT NULL,
  created_at    DATETIME(6)  NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  PRIMARY KEY (id),
  UNIQUE KEY ux_organizations_name (name)
) ENGINE=InnoDB;

CREATE TABLE locations (
  id              CHAR(36)     NOT NULL,
  organization_id CHAR(36)     NOT NULL,
  name            VARCHAR(200) NOT NULL,
  time_zone       VARCHAR(64)  NOT NULL DEFAULT 'Europe/London',
  case_ref_prefix VARCHAR(10)  NOT NULL DEFAULT 'CASE',
  is_active       TINYINT(1)   NOT NULL DEFAULT 1,
  created_at      DATETIME(6)  NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  PRIMARY KEY (id),
  UNIQUE KEY ux_locations_org_name (organization_id, name),
  CONSTRAINT fk_locations_org FOREIGN KEY (organization_id) REFERENCES organizations (id)
) ENGINE=InnoDB;

-- ---------------------------------------------------------------------
-- 2. USERS & ACCESS CONTROL
-- ---------------------------------------------------------------------
CREATE TABLE users (
  id               CHAR(36)     NOT NULL,
  organization_id  CHAR(36)     NOT NULL,
  external_subject VARCHAR(200) NOT NULL COMMENT 'Subject (sub/oid) claim from the identity provider',
  email            VARCHAR(320) NOT NULL,
  display_name     VARCHAR(200) NOT NULL,
  person_id        CHAR(36)     NULL COMMENT 'Optional link to a directory person (e.g. a volunteer)',
  is_active        TINYINT(1)   NOT NULL DEFAULT 1,
  created_at       DATETIME(6)  NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  last_login_at    DATETIME(6)  NULL,
  PRIMARY KEY (id),
  UNIQUE KEY ux_users_org_subject (organization_id, external_subject),
  KEY ix_users_email (email),
  CONSTRAINT fk_users_org    FOREIGN KEY (organization_id) REFERENCES organizations (id),
  CONSTRAINT fk_users_person FOREIGN KEY (person_id)       REFERENCES people (id) ON DELETE SET NULL
) ENGINE=InnoDB;

CREATE TABLE access_roles (
  id              CHAR(36)     NOT NULL,
  organization_id CHAR(36)     NOT NULL,
  name            VARCHAR(100) NOT NULL,
  description     VARCHAR(500) NULL,
  is_system       TINYINT(1)   NOT NULL DEFAULT 0,
  PRIMARY KEY (id),
  UNIQUE KEY ux_access_roles_org_name (organization_id, name),
  CONSTRAINT fk_access_roles_org FOREIGN KEY (organization_id) REFERENCES organizations (id)
) ENGINE=InnoDB;

CREATE TABLE access_role_permissions (
  access_role_id CHAR(36)     NOT NULL,
  permission     VARCHAR(100) NOT NULL,
  PRIMARY KEY (access_role_id, permission),
  CONSTRAINT fk_arp_role FOREIGN KEY (access_role_id) REFERENCES access_roles (id) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE user_location_roles (
  user_id        CHAR(36) NOT NULL,
  location_id    CHAR(36) NOT NULL,
  access_role_id CHAR(36) NOT NULL,
  PRIMARY KEY (user_id, location_id, access_role_id),
  KEY ix_ulr_location (location_id),
  CONSTRAINT fk_ulr_user     FOREIGN KEY (user_id)        REFERENCES users (id)        ON DELETE CASCADE,
  CONSTRAINT fk_ulr_location FOREIGN KEY (location_id)    REFERENCES locations (id)    ON DELETE CASCADE,
  CONSTRAINT fk_ulr_role     FOREIGN KEY (access_role_id) REFERENCES access_roles (id) ON DELETE CASCADE
) ENGINE=InnoDB;

-- ---------------------------------------------------------------------
-- 3. DIRECTORY (people & households)
-- ---------------------------------------------------------------------
CREATE TABLE people (
  id             CHAR(36)     NOT NULL,
  location_id    CHAR(36)     NOT NULL,
  first_name     VARCHAR(100) NOT NULL,
  last_name      VARCHAR(100) NOT NULL,
  preferred_name VARCHAR(100) NULL,
  date_of_birth  DATE         NULL,
  gender         VARCHAR(30)  NULL,
  concerns       TEXT         NULL COMMENT 'Safeguarding / risk notes visible to authorised staff',
  is_active      TINYINT(1)   NOT NULL DEFAULT 1,
  created_at     DATETIME(6)  NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  created_by     CHAR(36)     NULL,
  updated_at     DATETIME(6)  NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
  PRIMARY KEY (id),
  KEY ix_people_location_name (location_id, last_name, first_name),
  CONSTRAINT fk_people_location FOREIGN KEY (location_id) REFERENCES locations (id)
) ENGINE=InnoDB;

CREATE TABLE households (
  id                        CHAR(36)     NOT NULL,
  location_id               CHAR(36)     NOT NULL,
  name                      VARCHAR(200) NOT NULL,
  primary_contact_person_id CHAR(36)     NULL,
  is_active                 TINYINT(1)   NOT NULL DEFAULT 1,
  created_at                DATETIME(6)  NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  created_by                CHAR(36)     NULL,
  updated_at                DATETIME(6)  NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
  PRIMARY KEY (id),
  KEY ix_households_location_name (location_id, name),
  CONSTRAINT fk_households_location FOREIGN KEY (location_id)               REFERENCES locations (id),
  CONSTRAINT fk_households_contact  FOREIGN KEY (primary_contact_person_id) REFERENCES people (id) ON DELETE SET NULL
) ENGINE=InnoDB;

CREATE TABLE household_members (
  household_id CHAR(36)    NOT NULL,
  person_id    CHAR(36)    NOT NULL,
  member_type  VARCHAR(20) NOT NULL DEFAULT 'Adult',
  joined_at    DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  PRIMARY KEY (household_id, person_id),
  KEY ix_hm_person (person_id),
  CONSTRAINT ck_hm_member_type CHECK (member_type IN ('Adult','Child')),
  CONSTRAINT fk_hm_household FOREIGN KEY (household_id) REFERENCES households (id) ON DELETE CASCADE,
  CONSTRAINT fk_hm_person    FOREIGN KEY (person_id)    REFERENCES people (id)     ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE person_relationships (
  id                CHAR(36)    NOT NULL,
  person_id         CHAR(36)    NOT NULL,
  related_person_id CHAR(36)    NOT NULL,
  relationship_type VARCHAR(50) NOT NULL COMMENT 'e.g. Parent, Guardian, Sibling, Partner',
  has_legal_custody TINYINT(1)  NOT NULL DEFAULT 0,
  can_consent       TINYINT(1)  NOT NULL DEFAULT 0,
  PRIMARY KEY (id),
  UNIQUE KEY ux_rel_pair_type (person_id, related_person_id, relationship_type),
  CONSTRAINT ck_rel_not_self CHECK (person_id <> related_person_id),
  CONSTRAINT fk_rel_person  FOREIGN KEY (person_id)         REFERENCES people (id) ON DELETE CASCADE,
  CONSTRAINT fk_rel_related FOREIGN KEY (related_person_id) REFERENCES people (id) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE addresses (
  id         CHAR(36)     NOT NULL,
  person_id  CHAR(36)     NOT NULL,
  line1      VARCHAR(200) NOT NULL,
  line2      VARCHAR(200) NULL,
  city       VARCHAR(100) NULL,
  county     VARCHAR(100) NULL,
  postcode   VARCHAR(20)  NULL,
  country    VARCHAR(100) NULL DEFAULT 'United Kingdom',
  is_current TINYINT(1)   NOT NULL DEFAULT 1,
  PRIMARY KEY (id),
  KEY ix_addresses_person (person_id),
  KEY ix_addresses_postcode (postcode),
  CONSTRAINT fk_addresses_person FOREIGN KEY (person_id) REFERENCES people (id) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE phone_numbers (
  id           CHAR(36)    NOT NULL,
  person_id    CHAR(36)    NOT NULL,
  number       VARCHAR(30) NOT NULL,
  phone_type   VARCHAR(20) NOT NULL DEFAULT 'Mobile',
  is_preferred TINYINT(1)  NOT NULL DEFAULT 0,
  PRIMARY KEY (id),
  KEY ix_phones_person (person_id),
  CONSTRAINT ck_phone_type CHECK (phone_type IN ('Mobile','Home','Work','Other')),
  CONSTRAINT fk_phones_person FOREIGN KEY (person_id) REFERENCES people (id) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE email_addresses (
  id           CHAR(36)     NOT NULL,
  person_id    CHAR(36)     NOT NULL,
  address      VARCHAR(320) NOT NULL,
  email_type   VARCHAR(20)  NOT NULL DEFAULT 'Personal',
  is_preferred TINYINT(1)   NOT NULL DEFAULT 0,
  PRIMARY KEY (id),
  KEY ix_emails_person (person_id),
  CONSTRAINT ck_email_type CHECK (email_type IN ('Personal','Work','Other')),
  CONSTRAINT fk_emails_person FOREIGN KEY (person_id) REFERENCES people (id) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE custom_field_definitions (
  id           CHAR(36)     NOT NULL,
  location_id  CHAR(36)     NOT NULL,
  entity_type  VARCHAR(20)  NOT NULL,
  name         VARCHAR(100) NOT NULL,
  field_type   VARCHAR(20)  NOT NULL,
  options_json JSON         NULL COMMENT 'Array of allowed values for Choice fields',
  is_required  TINYINT(1)   NOT NULL DEFAULT 0,
  sort_order   INT          NOT NULL DEFAULT 0,
  PRIMARY KEY (id),
  UNIQUE KEY ux_cfd_loc_entity_name (location_id, entity_type, name),
  CONSTRAINT ck_cfd_entity CHECK (entity_type IN ('Person','Household','Case')),
  CONSTRAINT ck_cfd_type   CHECK (field_type IN ('Text','Number','Date','Boolean','Choice')),
  CONSTRAINT fk_cfd_location FOREIGN KEY (location_id) REFERENCES locations (id) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE custom_field_values (
  id            CHAR(36)       NOT NULL,
  definition_id CHAR(36)       NOT NULL,
  entity_id     CHAR(36)       NOT NULL,
  value_text    VARCHAR(2000)  NULL,
  value_number  DECIMAL(18,4)  NULL,
  value_date    DATE           NULL,
  value_bool    TINYINT(1)     NULL,
  updated_at    DATETIME(6)    NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
  PRIMARY KEY (id),
  UNIQUE KEY ux_cfv_def_entity (definition_id, entity_id),
  KEY ix_cfv_entity (entity_id),
  CONSTRAINT fk_cfv_definition FOREIGN KEY (definition_id) REFERENCES custom_field_definitions (id) ON DELETE CASCADE
) ENGINE=InnoDB;

-- ---------------------------------------------------------------------
-- 4. CONFIGURATION ("policies")
-- ---------------------------------------------------------------------
CREATE TABLE requirement_definitions (
  id                CHAR(36)      NOT NULL,
  location_id       CHAR(36)      NOT NULL,
  name              VARCHAR(150)  NOT NULL,
  description       VARCHAR(1000) NULL,
  requires_document TINYINT(1)    NOT NULL DEFAULT 0,
  requires_note     TINYINT(1)    NOT NULL DEFAULT 0,
  validity_days     INT           NULL COMMENT 'NULL = never expires',
  info_link         VARCHAR(500)  NULL,
  is_active         TINYINT(1)    NOT NULL DEFAULT 1,
  PRIMARY KEY (id),
  UNIQUE KEY ux_reqdef_loc_name (location_id, name),
  CONSTRAINT ck_reqdef_validity CHECK (validity_days IS NULL OR validity_days > 0),
  CONSTRAINT fk_reqdef_location FOREIGN KEY (location_id) REFERENCES locations (id) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE case_types (
  id           CHAR(36)      NOT NULL,
  location_id  CHAR(36)      NOT NULL,
  name         VARCHAR(150)  NOT NULL,
  description  VARCHAR(1000) NULL,
  subject_kind VARCHAR(20)   NOT NULL DEFAULT 'Household',
  is_active    TINYINT(1)    NOT NULL DEFAULT 1,
  PRIMARY KEY (id),
  UNIQUE KEY ux_case_types_loc_name (location_id, name),
  CONSTRAINT ck_case_types_subject CHECK (subject_kind IN ('Household','Person')),
  CONSTRAINT fk_case_types_location FOREIGN KEY (location_id) REFERENCES locations (id) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE case_stages (
  id           CHAR(36)     NOT NULL,
  case_type_id CHAR(36)     NOT NULL,
  name         VARCHAR(100) NOT NULL,
  sort_order   INT          NOT NULL,
  sla_days     INT          NULL COMMENT 'Target days to complete this stage',
  PRIMARY KEY (id),
  UNIQUE KEY ux_stages_type_order (case_type_id, sort_order),
  UNIQUE KEY ux_stages_type_name (case_type_id, name),
  CONSTRAINT fk_stages_case_type FOREIGN KEY (case_type_id) REFERENCES case_types (id) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE case_type_requirements (
  id                        CHAR(36)    NOT NULL,
  case_type_id              CHAR(36)    NOT NULL,
  requirement_definition_id CHAR(36)    NOT NULL,
  phase                     VARCHAR(20) NOT NULL,
  stage_id                  CHAR(36)    NULL COMMENT 'Required to leave this stage (phase = Stage)',
  is_mandatory              TINYINT(1)  NOT NULL DEFAULT 1,
  PRIMARY KEY (id),
  UNIQUE KEY ux_ctr (case_type_id, requirement_definition_id, phase, stage_id),
  CONSTRAINT ck_ctr_phase CHECK (phase IN ('Intake','Stage','Closeout')),
  CONSTRAINT ck_ctr_stage CHECK ((phase = 'Stage') = (stage_id IS NOT NULL)),
  CONSTRAINT fk_ctr_case_type FOREIGN KEY (case_type_id)              REFERENCES case_types (id)              ON DELETE CASCADE,
  CONSTRAINT fk_ctr_reqdef    FOREIGN KEY (requirement_definition_id) REFERENCES requirement_definitions (id),
  CONSTRAINT fk_ctr_stage     FOREIGN KEY (stage_id)                  REFERENCES case_stages (id)             ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE case_close_reasons (
  id           CHAR(36)     NOT NULL,
  case_type_id CHAR(36)     NOT NULL,
  name         VARCHAR(100) NOT NULL,
  PRIMARY KEY (id),
  UNIQUE KEY ux_close_reason (case_type_id, name),
  CONSTRAINT fk_close_reason_type FOREIGN KEY (case_type_id) REFERENCES case_types (id) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE volunteer_roles (
  id          CHAR(36)      NOT NULL,
  location_id CHAR(36)      NOT NULL,
  name        VARCHAR(100)  NOT NULL,
  scope       VARCHAR(20)   NOT NULL DEFAULT 'Person',
  description VARCHAR(1000) NULL,
  PRIMARY KEY (id),
  UNIQUE KEY ux_vol_roles_loc_name (location_id, name),
  CONSTRAINT ck_vol_roles_scope CHECK (scope IN ('Person','Household')),
  CONSTRAINT fk_vol_roles_location FOREIGN KEY (location_id) REFERENCES locations (id) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE volunteer_role_requirements (
  id                        CHAR(36)    NOT NULL,
  volunteer_role_id         CHAR(36)    NOT NULL,
  requirement_definition_id CHAR(36)    NOT NULL,
  stage                     VARCHAR(20) NOT NULL,
  PRIMARY KEY (id),
  UNIQUE KEY ux_vrr (volunteer_role_id, requirement_definition_id),
  CONSTRAINT ck_vrr_stage CHECK (stage IN ('Application','Approval','Onboarding')),
  CONSTRAINT fk_vrr_role   FOREIGN KEY (volunteer_role_id)         REFERENCES volunteer_roles (id) ON DELETE CASCADE,
  CONSTRAINT fk_vrr_reqdef FOREIGN KEY (requirement_definition_id) REFERENCES requirement_definitions (id)
) ENGINE=InnoDB;

CREATE TABLE arrangement_types (
  id           CHAR(36)      NOT NULL,
  case_type_id CHAR(36)      NOT NULL,
  name         VARCHAR(100)  NOT NULL,
  description  VARCHAR(1000) NULL,
  PRIMARY KEY (id),
  UNIQUE KEY ux_arr_types (case_type_id, name),
  CONSTRAINT fk_arr_types_case_type FOREIGN KEY (case_type_id) REFERENCES case_types (id) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE arrangement_functions (
  id                  CHAR(36)     NOT NULL,
  arrangement_type_id CHAR(36)     NOT NULL,
  name                VARCHAR(100) NOT NULL COMMENT 'e.g. Host Family, Caseworker, Panel Chair',
  min_count           INT          NOT NULL DEFAULT 1,
  max_count           INT          NULL,
  eligible_role_id    CHAR(36)     NULL COMMENT 'Must hold an approved volunteer role to be assigned',
  PRIMARY KEY (id),
  UNIQUE KEY ux_arr_fn (arrangement_type_id, name),
  CONSTRAINT ck_arr_fn_counts CHECK (min_count >= 0 AND (max_count IS NULL OR max_count >= min_count)),
  CONSTRAINT fk_arr_fn_type FOREIGN KEY (arrangement_type_id) REFERENCES arrangement_types (id) ON DELETE CASCADE,
  CONSTRAINT fk_arr_fn_role FOREIGN KEY (eligible_role_id)    REFERENCES volunteer_roles (id)   ON DELETE SET NULL
) ENGINE=InnoDB;

CREATE TABLE arrangement_type_requirements (
  id                        CHAR(36)    NOT NULL,
  arrangement_type_id       CHAR(36)    NOT NULL,
  requirement_definition_id CHAR(36)    NOT NULL,
  phase                     VARCHAR(20) NOT NULL,
  recurrence_days           INT         NULL COMMENT 'Monitoring: repeat every N days while active',
  PRIMARY KEY (id),
  UNIQUE KEY ux_atr (arrangement_type_id, requirement_definition_id, phase),
  CONSTRAINT ck_atr_phase CHECK (phase IN ('Setup','Monitoring','Closeout')),
  CONSTRAINT ck_atr_recur CHECK ((phase = 'Monitoring') = (recurrence_days IS NOT NULL) AND (recurrence_days IS NULL OR recurrence_days > 0)),
  CONSTRAINT fk_atr_type   FOREIGN KEY (arrangement_type_id)       REFERENCES arrangement_types (id) ON DELETE CASCADE,
  CONSTRAINT fk_atr_reqdef FOREIGN KEY (requirement_definition_id) REFERENCES requirement_definitions (id)
) ENGINE=InnoDB;

-- ---------------------------------------------------------------------
-- 5. CASES & ARRANGEMENTS
-- ---------------------------------------------------------------------
CREATE TABLE cases (
  id               CHAR(36)      NOT NULL,
  location_id      CHAR(36)      NOT NULL,
  case_type_id     CHAR(36)      NOT NULL,
  reference        VARCHAR(30)   NOT NULL,
  household_id     CHAR(36)      NULL,
  person_id        CHAR(36)      NULL,
  current_stage_id CHAR(36)      NOT NULL,
  status           VARCHAR(20)   NOT NULL DEFAULT 'Open',
  summary          VARCHAR(2000) NULL,
  opened_at        DATETIME(6)   NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  stage_entered_at DATETIME(6)   NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  closed_at        DATETIME(6)   NULL,
  close_reason_id  CHAR(36)      NULL,
  assigned_user_id CHAR(36)      NULL,
  created_by       CHAR(36)      NULL,
  updated_at       DATETIME(6)   NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6) COMMENT 'Optimistic concurrency token',
  PRIMARY KEY (id),
  UNIQUE KEY ux_cases_loc_ref (location_id, reference),
  KEY ix_cases_loc_status (location_id, status),
  KEY ix_cases_household (household_id),
  KEY ix_cases_person (person_id),
  KEY ix_cases_assignee (assigned_user_id, status),
  CONSTRAINT ck_cases_status  CHECK (status IN ('Open','Closed')),
  CONSTRAINT ck_cases_subject CHECK ((household_id IS NULL) <> (person_id IS NULL)),
  CONSTRAINT ck_cases_closed  CHECK ((status = 'Closed') = (closed_at IS NOT NULL)),
  CONSTRAINT ck_cases_dates   CHECK (closed_at IS NULL OR closed_at >= opened_at),
  CONSTRAINT fk_cases_location  FOREIGN KEY (location_id)      REFERENCES locations (id),
  CONSTRAINT fk_cases_type      FOREIGN KEY (case_type_id)     REFERENCES case_types (id),
  CONSTRAINT fk_cases_household FOREIGN KEY (household_id)     REFERENCES households (id),
  CONSTRAINT fk_cases_person    FOREIGN KEY (person_id)        REFERENCES people (id),
  CONSTRAINT fk_cases_stage     FOREIGN KEY (current_stage_id) REFERENCES case_stages (id),
  CONSTRAINT fk_cases_close     FOREIGN KEY (close_reason_id)  REFERENCES case_close_reasons (id),
  CONSTRAINT fk_cases_assignee  FOREIGN KEY (assigned_user_id) REFERENCES users (id) ON DELETE SET NULL
) ENGINE=InnoDB;

-- Per-location counter used to generate human-readable case references (CASE-000123).
CREATE TABLE case_reference_counters (
  location_id CHAR(36) NOT NULL,
  next_value  INT      NOT NULL DEFAULT 1,
  PRIMARY KEY (location_id),
  CONSTRAINT fk_crc_location FOREIGN KEY (location_id) REFERENCES locations (id) ON DELETE CASCADE
) ENGINE=InnoDB;

CREATE TABLE case_stage_history (
  id            CHAR(36)     NOT NULL,
  case_id       CHAR(36)     NOT NULL,
  from_stage_id CHAR(36)     NULL,
  to_stage_id   CHAR(36)     NOT NULL,
  changed_at    DATETIME(6)  NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  changed_by    CHAR(36)     NULL,
  comment       VARCHAR(1000) NULL,
  PRIMARY KEY (id),
  KEY ix_csh_case (case_id, changed_at),
  CONSTRAINT fk_csh_case FOREIGN KEY (case_id)       REFERENCES cases (id) ON DELETE CASCADE,
  CONSTRAINT fk_csh_from FOREIGN KEY (from_stage_id) REFERENCES case_stages (id),
  CONSTRAINT fk_csh_to   FOREIGN KEY (to_stage_id)   REFERENCES case_stages (id)
) ENGINE=InnoDB;

CREATE TABLE arrangements (
  id                  CHAR(36)      NOT NULL,
  case_id             CHAR(36)      NOT NULL,
  arrangement_type_id CHAR(36)      NOT NULL,
  status              VARCHAR(20)   NOT NULL DEFAULT 'Setup',
  requested_at        DATETIME(6)   NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  started_at          DATETIME(6)   NULL,
  ended_at            DATETIME(6)   NULL,
  cancelled_at        DATETIME(6)   NULL,
  reason              VARCHAR(1000) NULL,
  created_by          CHAR(36)      NULL,
  PRIMARY KEY (id),
  KEY ix_arr_case (case_id),
  KEY ix_arr_status (status),
  CONSTRAINT ck_arr_status CHECK (status IN ('Setup','Active','Ended','Cancelled')),
  -- Invariants CareTogether leaves as TODOs:
  CONSTRAINT ck_arr_end_after_start CHECK (ended_at IS NULL OR (started_at IS NOT NULL AND ended_at >= started_at)),
  CONSTRAINT ck_arr_cancel_before_start CHECK (cancelled_at IS NULL OR started_at IS NULL),
  CONSTRAINT fk_arr_case FOREIGN KEY (case_id)             REFERENCES cases (id) ON DELETE CASCADE,
  CONSTRAINT fk_arr_type FOREIGN KEY (arrangement_type_id) REFERENCES arrangement_types (id)
) ENGINE=InnoDB;

CREATE TABLE arrangement_assignments (
  id                      CHAR(36)    NOT NULL,
  arrangement_id          CHAR(36)    NOT NULL,
  arrangement_function_id CHAR(36)    NOT NULL,
  person_id               CHAR(36)    NULL,
  household_id            CHAR(36)    NULL,
  assigned_at             DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  unassigned_at           DATETIME(6) NULL,
  assigned_by             CHAR(36)    NULL,
  PRIMARY KEY (id),
  KEY ix_aa_arrangement (arrangement_id),
  KEY ix_aa_person (person_id),
  KEY ix_aa_household (household_id),
  CONSTRAINT ck_aa_subject CHECK ((person_id IS NULL) <> (household_id IS NULL)),
  CONSTRAINT ck_aa_dates   CHECK (unassigned_at IS NULL OR unassigned_at >= assigned_at),
  CONSTRAINT fk_aa_arrangement FOREIGN KEY (arrangement_id)          REFERENCES arrangements (id) ON DELETE CASCADE,
  CONSTRAINT fk_aa_function    FOREIGN KEY (arrangement_function_id) REFERENCES arrangement_functions (id),
  CONSTRAINT fk_aa_person      FOREIGN KEY (person_id)               REFERENCES people (id),
  CONSTRAINT fk_aa_household   FOREIGN KEY (household_id)            REFERENCES households (id)
) ENGINE=InnoDB;

-- ---------------------------------------------------------------------
-- 6. VOLUNTEERS
-- ---------------------------------------------------------------------
CREATE TABLE volunteer_role_applications (
  id                CHAR(36)      NOT NULL,
  volunteer_role_id CHAR(36)      NOT NULL,
  person_id         CHAR(36)      NULL,
  household_id      CHAR(36)      NULL,
  applied_at        DATETIME(6)   NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  status_override   VARCHAR(20)   NULL COMMENT 'Manual override of the computed status',
  override_reason   VARCHAR(1000) NULL,
  override_by       CHAR(36)      NULL,
  override_at       DATETIME(6)   NULL,
  PRIMARY KEY (id),
  UNIQUE KEY ux_vra_role_person (volunteer_role_id, person_id),
  UNIQUE KEY ux_vra_role_household (volunteer_role_id, household_id),
  CONSTRAINT ck_vra_subject  CHECK ((person_id IS NULL) <> (household_id IS NULL)),
  CONSTRAINT ck_vra_override CHECK (status_override IS NULL OR status_override IN ('Inactive','Denied')),
  CONSTRAINT fk_vra_role      FOREIGN KEY (volunteer_role_id) REFERENCES volunteer_roles (id) ON DELETE CASCADE,
  CONSTRAINT fk_vra_person    FOREIGN KEY (person_id)         REFERENCES people (id)          ON DELETE CASCADE,
  CONSTRAINT fk_vra_household FOREIGN KEY (household_id)      REFERENCES households (id)      ON DELETE CASCADE
) ENGINE=InnoDB;

-- ---------------------------------------------------------------------
-- 7. REQUIREMENT COMPLETIONS / EXEMPTIONS (shared by all subjects)
-- ---------------------------------------------------------------------
CREATE TABLE completed_requirements (
  id                        CHAR(36)    NOT NULL,
  location_id               CHAR(36)    NOT NULL,
  requirement_definition_id CHAR(36)    NOT NULL,
  subject_type              VARCHAR(20) NOT NULL,
  subject_id                CHAR(36)    NOT NULL,
  completed_at              DATETIME(6) NOT NULL,
  expires_at                DATETIME(6) NULL,
  completed_by              CHAR(36)    NULL,
  document_id               CHAR(36)    NULL,
  note_id                   CHAR(36)    NULL,
  recorded_at               DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  PRIMARY KEY (id),
  KEY ix_cr_subject (subject_type, subject_id, requirement_definition_id),
  KEY ix_cr_expiry (location_id, expires_at),
  CONSTRAINT ck_cr_subject CHECK (subject_type IN ('Case','Arrangement','Person','Household')),
  CONSTRAINT ck_cr_expiry  CHECK (expires_at IS NULL OR expires_at > completed_at),
  CONSTRAINT fk_cr_location FOREIGN KEY (location_id)               REFERENCES locations (id),
  CONSTRAINT fk_cr_reqdef   FOREIGN KEY (requirement_definition_id) REFERENCES requirement_definitions (id),
  CONSTRAINT fk_cr_document FOREIGN KEY (document_id)               REFERENCES documents (id) ON DELETE SET NULL,
  CONSTRAINT fk_cr_note     FOREIGN KEY (note_id)                   REFERENCES notes (id)     ON DELETE SET NULL
) ENGINE=InnoDB;

CREATE TABLE exempted_requirements (
  id                        CHAR(36)      NOT NULL,
  location_id               CHAR(36)      NOT NULL,
  requirement_definition_id CHAR(36)      NOT NULL,
  subject_type              VARCHAR(20)   NOT NULL,
  subject_id                CHAR(36)      NOT NULL,
  reason                    VARCHAR(1000) NOT NULL,
  exempt_until              DATETIME(6)   NULL COMMENT 'NULL = indefinitely',
  exempted_by               CHAR(36)      NULL,
  exempted_at               DATETIME(6)   NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  PRIMARY KEY (id),
  KEY ix_er_subject (subject_type, subject_id, requirement_definition_id),
  CONSTRAINT ck_er_subject CHECK (subject_type IN ('Case','Arrangement','Person','Household')),
  CONSTRAINT fk_er_location FOREIGN KEY (location_id)               REFERENCES locations (id),
  CONSTRAINT fk_er_reqdef   FOREIGN KEY (requirement_definition_id) REFERENCES requirement_definitions (id)
) ENGINE=InnoDB;

-- ---------------------------------------------------------------------
-- 8. NOTES & DOCUMENTS
-- ---------------------------------------------------------------------
CREATE TABLE notes (
  id           CHAR(36)    NOT NULL,
  location_id  CHAR(36)    NOT NULL,
  subject_type VARCHAR(20) NOT NULL,
  subject_id   CHAR(36)    NOT NULL,
  content      MEDIUMTEXT  NOT NULL,
  status       VARCHAR(20) NOT NULL DEFAULT 'Draft',
  occurred_at  DATETIME(6) NULL COMMENT 'When the contact/event happened (backdating)',
  created_by   CHAR(36)    NULL,
  created_at   DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  updated_at   DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
  approved_by  CHAR(36)    NULL,
  approved_at  DATETIME(6) NULL,
  PRIMARY KEY (id),
  KEY ix_notes_subject (subject_type, subject_id, created_at),
  KEY ix_notes_location_status (location_id, status),
  CONSTRAINT ck_notes_subject  CHECK (subject_type IN ('Case','Arrangement','Person','Household')),
  CONSTRAINT ck_notes_status   CHECK (status IN ('Draft','Approved')),
  CONSTRAINT ck_notes_approved CHECK ((status = 'Approved') = (approved_at IS NOT NULL)),
  CONSTRAINT fk_notes_location FOREIGN KEY (location_id) REFERENCES locations (id)
) ENGINE=InnoDB;

CREATE TABLE documents (
  id           CHAR(36)     NOT NULL,
  location_id  CHAR(36)     NOT NULL,
  subject_type VARCHAR(20)  NOT NULL,
  subject_id   CHAR(36)     NOT NULL,
  file_name    VARCHAR(255) NOT NULL,
  content_type VARCHAR(150) NOT NULL,
  size_bytes   BIGINT       NOT NULL,
  sha256       CHAR(64)     NOT NULL,
  storage_key  VARCHAR(500) NOT NULL COMMENT 'Server-generated key: {location}/{subjectType}/{subjectId}/{documentId}',
  uploaded_by  CHAR(36)     NULL,
  uploaded_at  DATETIME(6)  NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  is_deleted   TINYINT(1)   NOT NULL DEFAULT 0,
  PRIMARY KEY (id),
  UNIQUE KEY ux_documents_storage_key (storage_key),
  KEY ix_documents_subject (subject_type, subject_id),
  CONSTRAINT ck_documents_subject CHECK (subject_type IN ('Case','Arrangement','Person','Household')),
  CONSTRAINT ck_documents_size    CHECK (size_bytes >= 0),
  CONSTRAINT fk_documents_location FOREIGN KEY (location_id) REFERENCES locations (id)
) ENGINE=InnoDB;

-- ---------------------------------------------------------------------
-- 9. AUDIT (append-only history of every change)
-- ---------------------------------------------------------------------
CREATE TABLE audit_events (
  id          BIGINT       NOT NULL AUTO_INCREMENT,
  location_id CHAR(36)     NULL,
  occurred_at DATETIME(6)  NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
  user_id     CHAR(36)     NULL,
  entity_type VARCHAR(50)  NOT NULL,
  entity_id   VARCHAR(100) NOT NULL,
  action      VARCHAR(20)  NOT NULL,
  changes     JSON         NULL,
  PRIMARY KEY (id),
  KEY ix_audit_entity (entity_type, entity_id, occurred_at),
  KEY ix_audit_location_time (location_id, occurred_at),
  CONSTRAINT ck_audit_action CHECK (action IN ('Created','Updated','Deleted'))
) ENGINE=InnoDB;

-- Block UPDATE/DELETE on the audit trail.
DELIMITER $$
CREATE TRIGGER trg_audit_no_update BEFORE UPDATE ON audit_events FOR EACH ROW
BEGIN
  SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'audit_events is append-only';
END$$
CREATE TRIGGER trg_audit_no_delete BEFORE DELETE ON audit_events FOR EACH ROW
BEGIN
  SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'audit_events is append-only';
END$$
DELIMITER ;

-- ---------------------------------------------------------------------
-- 10. REPORTING VIEWS
-- ---------------------------------------------------------------------
CREATE OR REPLACE VIEW vw_open_cases AS
SELECT c.id, c.location_id, c.reference, ct.name AS case_type, cs.name AS stage,
       COALESCE(h.name, CONCAT(p.first_name, ' ', p.last_name)) AS subject_name,
       u.display_name AS assigned_to, c.opened_at, c.stage_entered_at,
       DATEDIFF(UTC_TIMESTAMP(), c.stage_entered_at) AS days_in_stage,
       cs.sla_days,
       (cs.sla_days IS NOT NULL AND DATEDIFF(UTC_TIMESTAMP(), c.stage_entered_at) > cs.sla_days) AS is_overdue
FROM cases c
JOIN case_types ct  ON ct.id = c.case_type_id
JOIN case_stages cs ON cs.id = c.current_stage_id
LEFT JOIN households h ON h.id = c.household_id
LEFT JOIN people p     ON p.id = c.person_id
LEFT JOIN users u      ON u.id = c.assigned_user_id
WHERE c.status = 'Open';

CREATE OR REPLACE VIEW vw_active_arrangements AS
SELECT a.id, c.location_id, c.reference AS case_reference, at.name AS arrangement_type,
       a.status, a.started_at,
       (SELECT COUNT(*) FROM arrangement_assignments aa
         WHERE aa.arrangement_id = a.id AND aa.unassigned_at IS NULL) AS assigned_count
FROM arrangements a
JOIN cases c              ON c.id = a.case_id
JOIN arrangement_types at ON at.id = a.arrangement_type_id
WHERE a.status IN ('Setup','Active');

CREATE OR REPLACE VIEW vw_expiring_requirements AS
SELECT cr.id, cr.location_id, rd.name AS requirement, cr.subject_type, cr.subject_id,
       cr.completed_at, cr.expires_at,
       DATEDIFF(cr.expires_at, UTC_TIMESTAMP()) AS days_until_expiry
FROM completed_requirements cr
JOIN requirement_definitions rd ON rd.id = cr.requirement_definition_id
WHERE cr.expires_at IS NOT NULL
  AND cr.expires_at BETWEEN UTC_TIMESTAMP() AND UTC_TIMESTAMP() + INTERVAL 30 DAY;

SET FOREIGN_KEY_CHECKS = 1;
