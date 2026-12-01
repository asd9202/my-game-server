-- 계정(accounts)과 계정에 연결된 로그인 수단(account_identities) 테이블.
--
-- 설계 요약
--   * account_id는 bigint identity. 내부 참조(FK)는 모두 이 값으로 해 이력성 테이블을 가볍게 유지한다.
--     외부 노출용 ID가 필요해지면 accounts에만 uuid 칼럼을 추가한다.
--   * account_id는 삭제 후에도 재사용하지 않는다(identity 시퀀스는 되돌리지 않는다).
--   * accounts에는 계정 자체의 상태만 둔다. 아이디/비밀번호·게스트·소셜 등 모든 로그인 수단은
--     account_identities의 행이며, 연동은 account_id를 유지한 채 행을 추가하는 것이다.
--   * 탈퇴는 소프트 삭제(deleted_at). 하드 삭제 시 account_identities는 CASCADE로 함께 지워진다.
--   * 코드성 칼럼(status, role, provider)은 smallint. 값의 의미는 COMMENT와 애플리케이션 enum이 정의하며,
--     0(UNSPECIFIED)은 저장하지 않고 한 번 쓴 번호는 바꾸거나 재사용하지 않는다.

-- updated_at을 애플리케이션이 빠뜨려도 항상 갱신되도록 트리거로 강제한다.
CREATE FUNCTION set_updated_at() RETURNS trigger
    LANGUAGE plpgsql AS
$$
BEGIN
    NEW.updated_at := now();
    RETURN NEW;
END;
$$;

CREATE TABLE accounts (
    account_id          bigint      GENERATED ALWAYS AS IDENTITY,

    -- 현재 상태만 둔다. 정지 사유·처리자 같은 이력은 별도 제재 테이블에서 관리한다.
    status              smallint    NOT NULL DEFAULT 1,
    -- 기간제 정지(status=2)의 해제 시각. 영구 제재는 banned(3)로 표현한다.
    suspended_until     timestamptz,
    -- GM 툴·운영 API 권한 구분. 일반 가입 경로로는 항상 user.
    role                smallint    NOT NULL DEFAULT 1,

    -- 약관 동의는 가입(게스트 포함)의 전제 조건이라 기본값 없이 애플리케이션이 반드시 넣게 한다.
    terms_agreed_at     timestamptz NOT NULL,
    -- 선택 동의. 철회하면 NULL로 되돌린다.
    marketing_agreed_at timestamptz,

    -- 휴면·비활성 게스트 정리 대상 판정에 사용. 가입을 첫 로그인으로 보고 NOT NULL로 둔다.
    -- (NULL을 허용하면 "last_login_at < 기준 시각" 조건에서 빠져 한 번도 로그인하지 않은 계정이 영원히 정리되지 않는다.)
    last_login_at       timestamptz NOT NULL DEFAULT now(),

    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    deleted_at          timestamptz,

    CONSTRAINT pk_accounts PRIMARY KEY (account_id),
    CONSTRAINT ck_accounts_status
        CHECK (status IN (1, 2, 3)),
    -- 정지 상태일 때만 해제 시각이 있다. 해제 시 status와 suspended_until을 함께 되돌려야 한다.
    CONSTRAINT ck_accounts_suspended_until
        CHECK ((status = 2) = (suspended_until IS NOT NULL)),
    CONSTRAINT ck_accounts_role
        CHECK (role IN (1, 2, 3))
);

COMMENT ON COLUMN accounts.status IS '1=active, 2=suspended, 3=banned';
COMMENT ON COLUMN accounts.role IS '1=user, 2=gm, 3=admin';

-- 비활성 계정(게스트) 정리 배치가 "마지막 로그인이 N일 전인 살아 있는 계정"을 전체 스캔 없이 찾기 위한 인덱스.
-- 이미 탈퇴한 계정은 대상이 아니므로 부분 인덱스로 크기를 줄인다.
CREATE INDEX ix_accounts_last_login_at ON accounts (last_login_at)
    WHERE deleted_at IS NULL;

CREATE TRIGGER trg_accounts_set_updated_at
    BEFORE UPDATE ON accounts
    FOR EACH ROW EXECUTE FUNCTION set_updated_at();

CREATE TABLE account_identities (
    -- 로그인 수단 종류. 소셜 로그인을 구현할 때 마이그레이션으로 값을 추가한다.
    provider              smallint    NOT NULL,
    -- 공급자 안에서의 사용자 식별자.
    --   password: 로그인 아이디 / guest: 서버가 발급한 게스트 ID / 소셜: 공급자의 user id
    provider_subject      text        NOT NULL,
    account_id            bigint      NOT NULL,
    -- password: Argon2id 인코딩 문자열 / guest: 클라이언트가 보관하는 게스트 비밀값의 해시
    -- 소셜은 공급자 토큰으로 검증하므로 NULL.
    credential_hash       text,
    credential_changed_at timestamptz,

    -- 무차별 대입 방지용 연속 실패 횟수와 잠금 해제 시각.
    -- 계정 단위로 잠그면 아이디만 아는 제3자가 비밀번호를 틀려 피해자의 게스트·소셜 로그인까지 막을 수 있으므로
    -- 로그인 수단별로 잠근다.
    failed_login_count    integer     NOT NULL DEFAULT 0,
    locked_until          timestamptz,

    created_at            timestamptz NOT NULL DEFAULT now(),
    last_used_at          timestamptz,

    -- 같은 로그인 수단이 두 계정에 연결되지 않게 하며, 로그인 시 조회 경로이기도 하다.
    -- 탈퇴(소프트 삭제) 계정의 행도 남아 있으므로 탈퇴한 아이디는 재사용할 수 없다.
    CONSTRAINT pk_account_identities PRIMARY KEY (provider, provider_subject),
    CONSTRAINT fk_account_identities_account_id
        FOREIGN KEY (account_id) REFERENCES accounts (account_id) ON DELETE CASCADE,
    -- 한 계정에 같은 종류의 로그인 수단은 하나만 연결한다. account_id FK 조회용 인덱스도 겸한다.
    CONSTRAINT ux_account_identities_account_id_provider UNIQUE (account_id, provider),
    CONSTRAINT ck_account_identities_provider
        CHECK (provider IN (1, 2)),
    -- password와 guest는 서버가 직접 비밀값을 검증하므로 해시가 반드시 있어야 한다.
    CONSTRAINT ck_account_identities_credential_required
        CHECK (provider NOT IN (1, 2) OR credential_hash IS NOT NULL),
    -- 로그인 아이디는 영문 소문자·숫자·밑줄, 최대 64자만 허용한다.
    -- 대문자·공백·비ASCII 문자를 막아 "보기엔 같은 아이디"(대소문자, 앞뒤 공백, 유니코드 정규화 차이)가
    -- 서로 다른 PK로 들어가는 것을 막고, PK만으로 유일성을 보장한다. 최소 길이 등 세부 정책은 애플리케이션에서 검증한다.
    CONSTRAINT ck_account_identities_password_subject_format
        CHECK (provider <> 1 OR provider_subject ~ '^[a-z0-9_]{1,64}$'),
    -- 공급자 user id는 길어야 수십 자(Google sub 21자, Apple sub 약 44자)라 255자면 충분하다.
    CONSTRAINT ck_account_identities_provider_subject_length
        CHECK (char_length(provider_subject) BETWEEN 1 AND 255),
    -- Argon2id 인코딩 문자열은 기본 파라미터에서 약 100자다. 파라미터를 키워도 넉넉하도록 255자로 둔다.
    CONSTRAINT ck_account_identities_credential_hash_length
        CHECK (char_length(credential_hash) <= 255),
    CONSTRAINT ck_account_identities_failed_login_count
        CHECK (failed_login_count >= 0)
);

COMMENT ON COLUMN account_identities.provider IS '1=password, 2=guest';
