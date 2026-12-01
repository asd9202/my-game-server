# 0004. .NET 데이터 접근: Npgsql + Dapper, 통합 테스트는 Testcontainers

- 상태: 채택
- 날짜: 2026-12-01

## 배경

게스트 로그인(ADR 0003)을 구현하면서 Login Server가 PostgreSQL에 처음으로 접근하게 되었다. AGENTS.md §0의 ".NET 데이터 접근 방식"이 미정이었고(후보: Npgsql + Dapper, EF Core), DB·Valkey를 쓰는 통합 테스트를 어떻게 띄울지도 정해야 했다.

## 결정

### 데이터 접근: Npgsql + Dapper

- `NpgsqlDataSource`(커넥션 풀)를 싱글턴으로 두고, 쿼리마다 연결을 열어 Dapper로 실행한다.
- SQL은 저장소 클래스(`PostgresAccountRepository` 등) 안에 상수 문자열로 두고 항상 파라미터 바인딩을 쓴다(AGENTS.md §5.1).
- 칼럼(snake_case) ↔ 프로퍼티(PascalCase) 매핑은 `DefaultTypeMap.MatchNamesWithUnderscores`로 처리해, SQL에 대문자 별칭을 달지 않는다(§5.1 식별자 소문자 규칙).
- Dapper 매핑용 행 타입은 저장소 내부에 두고, 밖으로는 도메인 타입(`GuestIdentity` 등)만 내보낸다.
- 로직 클래스는 저장소 인터페이스(`IAccountRepository`)에만 의존해 DB 없이 단위 테스트한다.

### 통합 테스트: Testcontainers

- 테스트가 `postgres:19`, `valkey/valkey:9.2` 컨테이너를 직접 띄우고, `deploy/db/migrations/V*.sql`을 파일명 순서대로 적용한 뒤 테스트 클래스가 끝나면 지운다.
- 통합 테스트 클래스에는 `[Trait("Category", "Integration")]`을 붙여, Docker 없이 단위 테스트만 돌릴 수 있게 한다.

## 이유

- 스키마의 단일 진실 공급원은 SQL 마이그레이션(`deploy/db/migrations`)이다. EF Core를 쓰면 EF 모델·마이그레이션과 SQL 마이그레이션이 이중으로 생기거나, EF 마이그레이션을 쓰지 않도록 계속 주의해야 한다.
- 데이터 변경 CTE, 부분 인덱스, `23505` 유니크 위반 처리(ADR 0003 연동 충돌)처럼 PostgreSQL 기능을 그대로 쓰는 쿼리가 많다. 직접 쓴 SQL이 그대로 실행되는 편이 의도가 분명하다.
- 실행되는 쿼리가 코드에 그대로 보여 학습·리뷰가 쉽다.
- Testcontainers는 Docker만 있으면 `dotnet test` 한 번으로 돌고, 로컬 개발용 Compose DB의 데이터를 건드리지 않는다. 운영과 같은 이미지 버전으로 검증할 수 있다.

## 결과

- 변경 추적·LINQ 쿼리 같은 ORM 편의 기능은 없다. 쿼리와 매핑을 직접 작성한다.
- 마이그레이션 도구가 정해지기 전까지 통합 테스트는 SQL 파일을 직접 실행한다. 도구가 정해지면 같은 도구로 적용하도록 바꾼다.
- 통합 테스트를 돌리려면 Docker가 켜져 있어야 하며, 첫 실행 때 이미지를 내려받느라 오래 걸릴 수 있다.
