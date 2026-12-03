# 0005. 아이디/비밀번호 로그인 · 계정 생성 · 연동

- 상태: 채택
- 날짜: 2026-12-03

## 배경

ADR 0003은 로그인 수단별 엔드포인트와 연동 흐름을 정했지만, 아이디/비밀번호(`provider=1`) 수단의 가입 방식과 아이디·비밀번호 정책은 "구현 시 정함"으로 남겨 두었다. 스키마([V0001](../../deploy/db/migrations/V0001__create_accounts.sql))는 이미 이 수단을 지원한다.

- `provider_subject`는 로그인 아이디이며 `^[a-z0-9_]{1,64}$`만 허용한다.
- `credential_hash`는 Argon2id 인코딩 문자열(최대 255자)이다.
- 무차별 대입 방지용 `failed_login_count`·`locked_until`이 로그인 수단별로 있다.

## 결정

### 엔드포인트

| 엔드포인트 | 인증 | 메시지 |
|---|---|---|
| `POST /v1/auth/password` | 없음 | `PasswordLoginRequest` / `PasswordLoginResponse` |
| `POST /v1/auth/link/password` | `Authorization: Bearer <session_token>` | `LinkPasswordRequest` / `LinkPasswordResponse` |

두 엔드포인트 모두 로그인 레이트 리밋(`RateLimiting:Login`, IP별)을 적용한다. 둘 다 Argon2id 해시를 계산하므로 CPU·메모리 고갈 공격을 막는 1차 방어선이다.

### 가입과 로그인을 한 요청으로

별도 가입 엔드포인트를 두지 않는다. `POST /v1/auth/password`는

- 아이디에 연결된 로그인 수단이 **없으면** 새 계정과 password 수단을 한 문장(데이터 변경 CTE)으로 만들고 바로 세션을 발급한다(`is_new_account = true`).
- **있으면** 비밀번호를 검증해 연결된 계정으로 로그인한다.

새 계정이 필요할 때만 `agree_terms`가 필수다. 없으면 `ERROR_CODE_TERMS_NOT_AGREED`(400)로 거절하고, 클라이언트는 약관을 보여 준 뒤 `agree_terms = true`로 다시 보낸다. 약관 확인보다 아이디·비밀번호 정책 검사를 먼저 해, 약관에 동의하고 다시 보낸 뒤에야 정책 위반을 알게 되는 일이 없게 한다.

동시에 같은 아이디로 두 요청이 생성을 시도하면 PK(`pk_account_identities`) 위반으로 한쪽만 성공한다. 진 쪽은 오류 대신 **기존 계정 로그인 경로로 한 번 다시 처리**한다(비밀번호가 같으면 로그인, 다르면 `INVALID_CREDENTIALS`). 단, 이긴 쪽이 세션 발급에 실패해 보상 삭제까지 끝낸 드문 경우에는 다시 조회해도 행이 없으므로 재시도하지 않고 500으로 실패시킨다.

### 정책

| 항목 | 신규 생성·연동 | 기존 계정 로그인 |
|---|---|---|
| 아이디 | 영문 대문자→소문자 정규화 후 `^[a-z0-9_]{4,20}$` | 정규화 후 저장 형식(`^[a-z0-9_]{1,64}$`)만 확인 |
| 비밀번호 | 8~128자, 조합 규칙 없음 | 1~128자 |

- 기존 계정 로그인에 저장 형식만 확인하는 이유: 나중에 정책을 강화해도 이미 가입한 유저가 로그인하지 못하는 일이 없게 하기 위해서다.
- 비밀번호는 NIST SP 800-63B를 따라 최소 길이만 두고 대문자·특수문자 강제 같은 조합 규칙은 두지 않는다. 상한(128자)은 거대한 입력으로 해시 비용을 키우는 것을 막는다.
- 아이디 정규화는 ASCII 대문자만 바꾼다. 비ASCII 문자는 그대로 두어 형식 검사에서 거절된다(문화권마다 다른 유니코드 소문자 변환을 피한다).
- 위반 시 `ERROR_CODE_INVALID_USERNAME`(400), `ERROR_CODE_INVALID_PASSWORD`(400).

### 해시: Argon2id (Isopoh.Cryptography.Argon2)

- .NET 기본 라이브러리에는 Argon2가 없어 NuGet 패키지 `Isopoh.Cryptography.Argon2`를 쓴다. 순수 C#이라 네이티브 의존이 없고, 표준(PHC) 인코딩 문자열(`$argon2id$v=19$m=19456,t=2,p=1$<salt>$<hash>`)을 만들고 검증까지 제공해 `credential_hash` 칼럼 설계와 그대로 맞는다.
  - 대안: Konscious(원시 해시 바이트만 제공해 salt·파라미터 인코딩을 직접 구현해야 함), NSec/libsodium(빠르지만 네이티브 바이너리 의존).
- 파라미터는 OWASP 최소 권장값 m=19MiB, t=2, p=1. 파라미터가 인코딩 문자열에 들어 있으므로, 나중에 올려도 기존 해시는 저장된 값으로 검증된다(재해시 정책은 필요해질 때 정한다).
- 해시는 `IPasswordHasher` 뒤에 두어 로그인 로직을 Argon2 비용 없이 단위 테스트한다.

### 연속 실패 잠금

- 로그인 수단(아이디)별로 센다(V0001 설계: 계정 단위로 잠그면 아이디만 아는 제3자가 피해자의 게스트·소셜 로그인까지 막을 수 있다).
- 설정 `PasswordLogin:MaxFailedAttempts`(기본 5)번 연속으로 틀리면 `PasswordLogin:LockoutSeconds`(기본 900초) 동안 잠그고 횟수를 0으로 되돌린다. 잠금이 풀리면 다시 5번의 기회가 있다.
- 실패 기록은 `UPDATE` 한 문장 안에서 `failed_login_count + 1`을 계산해, 동시 실패가 서로를 덮어쓰지 않게 한다.
- 실패 기록 `UPDATE`는 이미 잠긴 행(`locked_until > now`)을 건드리지 않는다. 잠금 확인은 조회 시점 값이라 잠기기 직전에 동시에 들어온 요청들은 검증까지 가는데, 그 오답들이 잠금 뒤에 기록되며 횟수를 0부터 다시 세거나 잠금을 뒤로 미는 것을 막는다. 따라서 잠금 한 번당 시도 수는 "MaxFailedAttempts + 그 순간의 동시 요청 수"로 제한된다. 시도를 검증 전에 원자적으로 예약(먼저 증가, 성공 시 초기화)하면 완전히 막을 수 있지만, 레이트 리밋이 동시 요청 수를 제한하므로 지금은 단순한 쪽을 택했다.
- 잠금 확인을 **비밀번호 검증보다 먼저** 한다. 잠긴 동안 해시 비용을 쓰지 않고, 잠긴 동안에도 정답 여부가 응답으로 드러나 대입이 계속되는 것을 막는다. 잠금 중 응답은 `ERROR_CODE_IDENTITY_LOCKED`(403).
- 로그인에 성공하면 횟수와 잠금을 초기화한다.

### 응답 순서

1. 탈퇴 계정 → `INVALID_CREDENTIALS`(게스트와 같은 규칙. 탈퇴한 아이디는 재사용할 수 없다)
2. 잠금 중 → `IDENTITY_LOCKED`
3. 비밀번호 불일치 → 실패 기록 후 `INVALID_CREDENTIALS`
4. 계정 상태(정지·차단) → `ACCOUNT_SUSPENDED` / `ACCOUNT_BANNED` (비밀번호가 맞은 뒤에만 알려 준다)
5. 세션 발급 → 로그인 시각 기록(+ 실패 횟수 초기화)

신규 생성 직후 세션 발급에 실패하면 게스트와 같이 방금 만든 계정을 지운다(아무도 쓰지 않는 아이디가 선점된 채 남지 않게).

### 연동

- 세션 토큰은 ASP.NET Core 인증 핸들러(`SessionAuthenticationHandler`, 스킴 `Session`)가 `login:session:{token}`을 Valkey에서 조회해 검증한다. 없거나 만료면 `ERROR_CODE_UNAUTHENTICATED`(401, protobuf 바디).
- 연동은 ADR 0003대로 "먼저 조회하지 않고 바로 삽입"하고, 제약 위반으로 충돌을 판정한다.
  - `pk_account_identities` 위반 → 아이디가 다른 계정에 연결됨 → `ERROR_CODE_IDENTITY_ALREADY_LINKED`(409)
  - `ux_account_identities_account_id_provider` 위반 → 이 계정에 이미 password 수단이 있음 → `ERROR_CODE_PROVIDER_ALREADY_LINKED`(409)
  - 두 제약을 모두 어기면(이 계정에 이미 같은 아이디) PostgreSQL은 한 가지 위반만 알려 준다. 현재는 먼저 만든 PK 인덱스의 위반이 보고되지만 이는 구현 세부라, PK 위반이면 소유자를 조회해 이 계정이면 `PROVIDER_ALREADY_LINKED`로 바로잡는다(통합 테스트로 확인).
- 탈퇴했거나 로그인할 수 없는 상태(정지 중·차단)인 계정에는 연동하지 않는다. 제재 시 세션을 지우지 않으므로, 남은 세션으로 로그인 수단을 늘리지 못하게 하기 위해서다. 이 경우 `UNAUTHENTICATED`.
- 인증 핸들러는 기본 스킴으로 등록하지 않고 연동 엔드포인트에만 지정한다(`RequireSession()`). 기본 스킴이면 헬스체크·로그인 요청에 Authorization 헤더가 섞여 와도 Valkey를 조회하고, Valkey 장애 때 인증이 필요 없는 로그인까지 실패한다.

### 공통 단계 분리

두 번째 수단을 구현하면서 ADR 0003에서 예고한 대로 수단 검증 이후의 공통 단계(계정 상태 확인, 세션 발급, 신규 계정 보상 삭제)를 `LoginFinalizer`로 분리했다. 저장소 메서드도 `(provider, subject)`를 받는 형태로 일반화했다(`FindIdentityAsync`, `CreateAccountWithIdentityAsync`, `RecordLoginAsync`).

## 이유

- 가입 요청을 따로 두면 클라이언트가 "가입 → 로그인" 두 번 왕복해야 하고, 게스트·소셜이 이미 "없으면 생성" 방식(ADR 0003)이라 수단마다 흐름이 달라진다.
- 아이디 존재 여부는 이 흐름에서 숨길 수 없다(없는 아이디는 `TERMS_NOT_AGREED` 또는 생성, 있는 아이디는 `INVALID_CREDENTIALS`). 별도 가입 방식에서도 "이미 사용 중인 아이디"로 드러나는 정보라 추가 위험은 작고, IP별 레이트 리밋과 수단별 잠금으로 대입을 막는다.

## 결과

- 아이디를 잘못 입력하면(오타) 약관에 동의한 경우 새 계정이 만들어진다. 클라이언트는 `is_new_account = true`일 때 "새 계정이 만들어졌습니다"를 분명히 알려야 한다.
- Argon2id는 요청당 수십 ms·19MiB를 쓴다. 레이트 리밋 한도와 서버 메모리를 함께 고려해야 한다.
- 아이디만 알면 누구나 15분마다 5번 틀려서 그 아이디의 password 로그인을 계속 잠가 둘 수 있다(잠금형 방어의 알려진 한계). 잠금은 수단별이라 같은 계정의 게스트·소셜 로그인은 막히지 않는다. 실제로 문제가 되면 (IP, 아이디) 단위 집계, 점진적 지연, CAPTCHA 단계를 검토한다.
- 기존 계정 로그인은 세션을 먼저 발급한 뒤 로그인 시각을 기록한다. 기록(DB) 단계가 실패하면 클라이언트는 500을 받지만 발급된 세션은 TTL 동안 Valkey에 남고 실패 횟수도 초기화되지 않는다(게스트와 같은 동작). 세션 삭제 API가 생기면 보상 처리를 검토한다.
- 비밀번호 변경·재설정, 연동 해제, 재해시(파라미터 상향) 정책은 이 ADR의 범위가 아니다.
