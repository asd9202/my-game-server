# AGENTS.md

이 문서는 이 저장소에서 작업하는 **모든 AI 에이전트와 사람 기여자**를 위한 작업 지침입니다.
프로젝트 개요는 [README.md](README.md)에 있으며, 이 문서는 그것을 바탕으로 **어떻게 작업해야 하는지**를 정의합니다.

> 문서 우선순위: 사용자의 명시적 지시 > 이 문서(AGENTS.md) > 각 서비스 디렉터리의 하위 AGENTS.md(생기는 경우) > 일반 관례
> 이 문서와 실제 코드가 어긋나면 **임의로 한쪽에 맞추지 말고** 사용자에게 알리세요.

---

## 0. 현재 상태와 미확정 사항

프로젝트는 **초기 설계 단계**입니다. 아래 항목은 아직 확정되지 않았으며, 에이전트가 임의로 결정하지 않습니다.
결정이 필요한 작업이라면 선택지와 트레이드오프를 제시하고 사용자 확인을 받은 뒤, `docs/adr/`에 ADR로 기록합니다.

| 항목 | 상태 | 후보 |
|---|---|---|
| C++ 비동기 네트워크 라이브러리 | 미정 | Boost.Asio, standalone Asio |
| C++ Redis 클라이언트 | 미정 | redis-plus-plus, hiredis |
| C++ 패키지 매니저 | 미정 | vcpkg(manifest 모드), Conan |
| C++ 테스트 프레임워크 | 미정 | GoogleTest, Catch2 |
| ASP.NET Core API 스타일 | **결정: Minimal API** ([ADR 0001](docs/adr/0001-aspnetcore-minimal-api.md)) | ~~Controller~~ |
| .NET 데이터 접근 방식 | **결정: Npgsql + Dapper**, 통합 테스트는 Testcontainers ([ADR 0004](docs/adr/0004-dotnet-data-access-dapper.md)) | ~~EF Core~~ |
| C++ PostgreSQL 클라이언트 (채팅 서버에 DB가 필요해질 때) | 미정 | libpqxx, libpq |
| 데이터 저장소 버전·환경별 구성 | **결정: PostgreSQL 19 + Valkey 9.2, 로컬은 Docker Compose** ([ADR 0002](docs/adr/0002-datastores-postgresql-valkey.md)) | ~~Redis~~ |
| DB 마이그레이션 도구 | 미정 | Flyway(현재 `V0001__` 명명과 호환), 단순 SQL 스크립트 실행 |
| 게이트웨이 토큰 검증 방식 | 미정 | Login Server gRPC 호출, Redis 직접 조회 |
| 메시지 큐 | 필요 시 도입 | Redis Streams(경량·단순), Kafka(대용량·재처리·다수 컨슈머) |
| 게이트웨이 ↔ 채팅 전송 방식 | 미정 | gRPC 양방향 스트리밍, 자체 TCP 프로토콜 |
| CI/CD | 미정 (현재 로컬 빌드) | GitHub Actions + 컨테이너 레지스트리 |

결정이 내려지면 이 표를 갱신하세요.

---

## 1. 아키텍처

### 1.1 서비스

| 서비스 | 디렉터리 | 언어 | 외부(클라) 인터페이스 | 내부 인터페이스 | 저장소 |
|---|---|---|---|---|---|
| Login Server | `services/login-server` | C# / ASP.NET Core (.NET 10) | HTTP (REST, protobuf 바디) | gRPC 서버 (토큰 검증 등) | PostgreSQL, Redis |
| Gateway Server | `services/gateway-server` | C++26 | TCP 소켓 | gRPC 클라이언트, TCP 소켓 | Redis |
| Chat Server | `services/chat-server` | C++26 | 없음 (게이트웨이 경유) | gRPC 서버, TCP 소켓 | Redis (+ 필요 시 PostgreSQL) |

저장소: 문서에서 말하는 "Redis"는 Redis 프로토콜을 뜻하며, 실제 서버는 호환 포크인 **Valkey 9.2**입니다. PostgreSQL은 **19**를 사용합니다 ([ADR 0002](docs/adr/0002-datastores-postgresql-valkey.md)).

언어 분담 원칙: **HTTP 웹 서버는 ASP.NET Core**, **실시간 TCP 소켓 서버는 C++** 로 작성합니다. 새 서비스도 이 기준을 따릅니다.

### 1.2 통신 원칙

- **클라이언트 ↔ 서버**: HTTP(로그인 등 요청/응답성 작업), TCP 소켓(실시간 세션).
- **서버 ↔ 서버**: gRPC(요청/응답, 제어성 호출), TCP 소켓(고빈도 패킷 중계가 필요한 경우).
- **모든 메시지 스키마는 protobuf로 정의**합니다. JSON 등 별도 스키마를 새로 만들지 않습니다.
  (HTTP도 기본 바디는 protobuf. 디버깅 편의를 위한 JSON 매핑은 protobuf의 표준 JSON 매핑만 사용)
- 클라이언트는 **게이트웨이만** TCP로 접속합니다. 내부 서버(채팅 등)를 클라이언트에 직접 노출하지 않습니다.
- 서버 간 호출에는 항상 **타임아웃(deadline)** 을 지정합니다.

### 1.3 인증 흐름

1. `POST /v1/auth/<수단>` (Login Server, 예: `/v1/auth/guest`) → 로그인 수단 검증(PostgreSQL) → 세션 토큰 발급 → Redis에 TTL과 함께 저장 → 토큰 + 게이트웨이 주소 응답
2. 클라이언트가 게이트웨이에 TCP 접속 → 첫 패킷으로 토큰 전달
3. 게이트웨이가 토큰을 검증(gRPC로 Login Server 호출 또는 Redis 조회 — §0 미확정) → 세션 바인딩
4. 인증 전 연결은 인증 패킷 외에는 모두 거부하고, 일정 시간 내 인증하지 않으면 끊습니다.

계정 생성·로그인 수단 연동도 Login Server가 담당합니다. 게스트 우선 흐름(최초 게스트 로그인 = 계정 생성), 소셜 신규 유저의 즉시 계정 생성, 연동 충돌 시 거부 후 기존 계정 로그인 안내 정책은 [ADR 0003](docs/adr/0003-account-creation-and-linking.md)을 따릅니다.

로그인 엔드포인트는 **수단별로 분리**합니다(`/v1/auth/guest`, `/v1/auth/password`, `/v1/auth/<소셜 공급자>` …). 하나의 엔드포인트에서 `oneof`로 수단을 나누지 않습니다.
- 수단별: 요청 메시지, 로그인 수단 조회·검증, 계정 생성 여부, 해시·잠금·레이트 리밋 정책.
- 공통: 계정 상태 확인(탈퇴·정지·차단) → 세션 토큰 발급 → 로그인 시각 기록 → 게이트웨이 주소 응답. 상태 확인·세션 발급·신규 계정 보상 삭제는 `Auth/LoginFinalizer`에 있고, 수단별 서비스(`GuestLoginService`, `PasswordLoginService` …)가 이를 재사용합니다. 저장소는 `(provider, subject)`로 로그인 수단을 다룹니다(`IAccountRepository`).
- 아이디/비밀번호 수단의 가입(없으면 생성)·정책·잠금·연동 규칙은 [ADR 0005](docs/adr/0005-password-login.md)를 따릅니다.
- 인증이 필요한 요청(계정 연동 등)은 `Authorization: Bearer <session_token>`으로 받고, `SessionAuthenticationHandler`(스킴 `Session`)가 검증합니다. 엔드포인트에는 `.RequireSession()`을 붙이고(`Session`은 기본 스킴이 아니라서 스킴 없는 `.RequireAuthorization()`만 붙이면 401이 아니라 500이 납니다) account_id는 `SessionAuthentication.GetAccountId(user)`로 읽습니다.

### 1.4 메시지 큐 도입 기준

메시지 큐는 **필요가 생겼을 때만** 도입합니다. 도입 전 ADR을 작성합니다.

- **Redis Streams / 리스트 큐**: 단일 클러스터 내 비동기 작업, 소규모 이벤트 전달, 운영 부담 최소화가 우선일 때.
- **Kafka**: 이벤트 보존·재처리, 다수 컨슈머 그룹, 높은 처리량, 서비스 간 이벤트 소싱이 필요할 때.
- 채팅 브로드캐스트 같은 휘발성 팬아웃은 우선 **Redis Pub/Sub**로 처리합니다.

---

## 2. 저장소 구조

```
my-game-server/
├── AGENTS.md / CLAUDE.md / README.md
├── CMakeLists.txt                # C++ 루트 빌드 (gateway, chat, libs/cpp 포함)
├── MyGameServer.slnx             # .NET 솔루션 (XML 형식 .slnx, login, libs/dotnet, dummy-client 포함)
├── global.json                   # .NET SDK 버전 고정 + 테스트 러너(Microsoft.Testing.Platform) 지정
├── Directory.Build.props         # 모든 .NET 프로젝트 공통 빌드 설정
├── Directory.Packages.props      # NuGet 패키지 버전 중앙 관리
├── .editorconfig                 # C# 포맷·명명 규칙 (dotnet format 기준)
├── proto/                        # protobuf 단일 진실 공급원 (Single Source of Truth)
│   ├── common/                   # 공통 타입, 에러 코드, 패킷 ID
│   ├── client/                   # 클라이언트 ↔ 서버 메시지 (login, gateway, chat)
│   └── internal/                 # 서버 ↔ 서버 메시지 및 gRPC 서비스 정의
├── services/
│   ├── login-server/             # ASP.NET Core
│   │   ├── src/LoginServer/      # 서비스 프로젝트
│   │   └── tests/LoginServer.Tests/
│   ├── gateway-server/           # C++ (CMake)
│   │   ├── src/  include/  tests/
│   │   └── CMakeLists.txt
│   └── chat-server/              # C++ (CMake)
│       ├── src/  include/  tests/
│       └── CMakeLists.txt
├── libs/
│   ├── cpp/                      # C++ 공용 코드 (TCP 세션·패킷 프레이밍, 로깅, 설정, Redis 래퍼 등)
│   └── dotnet/                   # .NET 공용 코드 (공통 설정, 생성된 proto 참조 등)
│       └── MyGame.Protocol/      # proto/ 전체를 빌드 시 C#으로 생성하는 프로젝트
├── tools/
│   └── dummy-client/             # C# 더미 클라이언트 (기능 확인 · 시나리오 · 부하 테스트)
│       ├── src/DummyClient/
│       │   ├── Network/          # 서버 통신: 로그인 서버 HTTP 호출(LoginApiClient), TCP 연결·패킷 프레이밍(§3.3)
│       │   ├── Session/          # ClientSession: 로그인·접속·송수신 등 실제 기능 (단일 구현), 게스트 자격 증명 보관
│       │   ├── Interactive/      # 대화형 모드: 입력 명령 → ClientSession 기능 호출
│       │   └── Scenarios/        # 시나리오/봇 모드: 정해진 흐름을 N개 세션으로 실행
│       └── tests/DummyClient.Tests/
├── deploy/
│   ├── docker/                   # 서비스별 Dockerfile, docker-compose.yml
│   └── db/migrations/            # PostgreSQL 마이그레이션 (버전 번호 순)
├── config/                       # 환경별 서비스 설정 (비밀 값 제외)
│   ├── local/                    # 로컬 개발
│   ├── dev/                      # 개발/테스트 서버
│   └── prod/                     # 운영
├── scripts/                      # proto 코드 생성, 빌드, 로컬 실행 스크립트
└── docs/
    └── adr/                      # 아키텍처 결정 기록 (NNNN-title.md)
```

규칙:
- 새 서비스는 `services/<name>-server/` 형식으로 추가합니다.
- 두 개 이상의 서비스가 쓰는 코드는 `libs/`로 올립니다. 서비스 간 소스 직접 참조는 금지합니다.
- **생성 코드(protobuf/gRPC 출력물)는 커밋하지 않습니다.** 빌드 시 생성합니다.
- `deploy/`와 `config/`의 역할을 구분합니다.
  - `deploy/`: 배포·인프라 정의 (Dockerfile, Compose, DB 마이그레이션, `.env.example`).
  - `config/<환경>/`: 서비스가 읽는 **비밀이 아닌** 설정 (포트, 타임아웃, 로그 레벨, 최대 패킷 크기 등). 파일명은 `<service>.<확장자>` (예: `config/local/login-server.json`, `config/dev/gateway-server.toml`).
  - `config/`에도 §7.1이 그대로 적용됩니다. 비밀 값·실제 IP/호스트는 넣지 않고 환경 변수로 주입하며, 설정 파일에는 변수 이름만 둡니다.
- 빈 디렉터리는 `.gitkeep`으로 유지하고, 실제 파일이 생기면 `.gitkeep`을 삭제합니다.
- 디렉터리가 아직 없다면 위 구조에 맞춰 생성하되, 구조 자체를 바꾸려면 사용자 확인을 받습니다.

---

## 3. Protobuf 규칙

`proto/`는 모든 언어가 공유하는 계약입니다. 변경 시 가장 신중해야 하는 영역입니다.

### 3.1 작성 규칙
- `syntax = "proto3";` 사용.
- 패키지: `mygame.<영역>.v<버전>` (예: `mygame.chat.v1`, `mygame.internal.auth.v1`).
- C# 네임스페이스 옵션: `option csharp_namespace = "MyGame.Protocol.Chat.V1";` 형식. (C++은 패키지에서 `mygame::chat::v1`로 자동 생성)
- 파일명 `snake_case.proto`, 메시지 `PascalCase`, 필드 `snake_case`, enum 값 `UPPER_SNAKE_CASE` + 타입명 접두사, 첫 값은 `<TYPE>_UNSPECIFIED = 0`.
- 요청/응답 쌍은 `XxxRequest` / `XxxResponse`로 명명합니다.
- 에러는 공통 `ErrorCode` enum(`proto/common`)을 사용합니다.

### 3.2 호환성 (반드시 준수)
- 이미 사용된 **필드 번호를 재사용하거나 타입을 변경하지 않습니다.**
- 필드 삭제 시 `reserved`로 번호와 이름을 예약합니다.
- 호환이 깨지는 변경은 새 버전 패키지(`v2`)로 추가합니다.
- proto를 변경하면 **영향받는 모든 서비스(C++/C#)를 함께 빌드**해 확인합니다.

### 3.3 TCP 패킷 프레이밍 (초안 — 구현 시 ADR로 확정)
```
+----------------+----------------+---------------------------+
| length (u32)   | packet_id (u16)| payload (protobuf bytes)  |
| big-endian     | big-endian     | length - 2 bytes          |
+----------------+----------------+---------------------------+
```
- `packet_id`는 `proto/common`의 enum으로 관리합니다. 숫자를 코드에 하드코딩하지 않습니다.
- 최대 패킷 크기를 설정값으로 두고, 초과 시 연결을 끊습니다.
- 수신 측은 부분 수신(fragmentation)과 다중 패킷 합쳐짐(coalescing)을 모두 처리해야 합니다.

---

## 4. 언어별 코딩 규칙

### 4.1 C++ (Gateway / Chat Server, `libs/cpp`)
- 표준: **C++26** (`CMAKE_CXX_STANDARD 26`, `CMAKE_CXX_STANDARD_REQUIRED ON`). 컴파일러가 해당 값을 지원하지 않으면 `-std=c++2c`를 사용합니다. 그 외 표준 플래그를 임의로 바꾸지 마세요.
- 빌드 시스템: **CMake**(+ Ninja 권장). 루트 `CMakeLists.txt`가 `libs/cpp`와 각 서비스를 `add_subdirectory`로 묶습니다. 패키지 매니저는 §0 결정에 따름.
- 경고: `-Wall -Wextra -Wpedantic`(MSVC는 `/W4`), 신규 코드는 경고 0 유지.
- 포맷/정적 분석: `.clang-format`, `.clang-tidy`를 저장소 루트에 두고 따릅니다.
- 명명: 타입 `PascalCase`, 함수/변수 `snake_case`, 멤버 변수 `snake_case_`, 상수 `kPascalCase`, 네임스페이스 `mygame::gateway`, `mygame::chat`, `mygame::common`.
- 메모리: raw `new`/`delete` 금지, RAII와 스마트 포인터 사용. 소유권이 없는 참조는 참조/`std::span`/`std::string_view`.
- 에러 처리: 예상 가능한 실패는 `std::expected`, 예외는 진짜 예외 상황에만. 네트워크 콜백에서 예외가 I/O 스레드 밖으로 새지 않게 합니다.
- 네트워킹 (라이브러리는 §0 결정에 따름):
  - 비동기 I/O 모델(Asio `io_context` + 스레드 풀)을 사용하고, I/O 스레드에서 블로킹 호출(동기 DB/Redis 쿼리, `sleep`, 무거운 연산) 금지.
  - 세션 단위 작업은 strand 등으로 직렬화해 락 없이 처리하는 것을 우선하고, 공유 상태에 락이 필요하면 범위를 최소화합니다.
  - 세션 수명은 `std::shared_ptr`/`enable_shared_from_this`로 관리해 비동기 콜백 중 해제되지 않게 합니다.
  - 송수신 버퍼는 재사용(풀링)하고, 패킷 프레이밍은 §3.3을 따르며 `libs/cpp`의 공용 구현을 사용합니다.
  - 송신 큐 길이 상한을 두어 느린 클라이언트가 메모리를 무한히 쓰지 않게 합니다.
  - `SIGINT`/`SIGTERM` 수신 시 새 연결을 막고 기존 세션을 정리하는 graceful shutdown을 구현합니다.
- gRPC: C++ gRPC(`grpc++`)의 async 또는 callback API를 사용하고, 모든 호출에 deadline을 지정합니다.
- 테스트: §0에서 정한 프레임워크 + CTest. 네트워크 계층은 루프백 소켓을 이용한 통합 테스트로 검증합니다.

### 4.2 C# (Login Server, `libs/dotnet`)
- 대상 프레임워크 `net10.0`(.NET 10 LTS), 언어 버전은 SDK 기본값(C# 14) — `LangVersion`을 `preview`/`latest`로 올리지 않습니다. `Directory.Build.props`에서 공통 설정을 관리합니다.
- `<Nullable>enable</Nullable>`, `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, `<ImplicitUsings>enable</ImplicitUsings>`.
- 패키지 버전은 `Directory.Packages.props`(Central Package Management)로 중앙 관리합니다.
- 솔루션 파일은 **`.slnx`(XML 형식)** 하나만 사용합니다. 구형 `.sln`을 만들거나 함께 두지 않습니다. 프로젝트 추가는 `dotnet sln MyGameServer.slnx add --solution-folder <폴더> <경로.csproj>`로 하고, 플랫폼은 기본값(Any CPU)을 쓰므로 `<Configurations>` 블록을 넣지 않습니다.
- 포맷: `.editorconfig` 기준, `dotnet format`으로 검증.
- 명명: .NET 표준 규칙(타입/메서드/프로퍼티 `PascalCase`, 지역변수/매개변수 `camelCase`, private 필드 `_camelCase`, 비동기 메서드 `Async` 접미사).
- 비동기: `async`/`await` 사용, `.Result`/`.Wait()` 금지, `CancellationToken`을 끝까지 전달.
- 웹 서버: **ASP.NET Core** (API 스타일은 §0 결정에 따름). HTTP API와 내부 gRPC 서비스(`Grpc.AspNetCore`)를 같은 호스트에서 제공하되, **포트를 분리**해 gRPC 포트는 내부망에만 노출합니다.
- HTTP 바디는 protobuf(`application/x-protobuf`)로 처리합니다. 직렬화는 공용 입출력 포매터/헬퍼로 한 곳에서 처리하고, 엔드포인트마다 직접 파싱하지 않습니다.
- 로그인 엔드포인트에는 ASP.NET Core 내장 레이트 리미터(`Microsoft.AspNetCore.RateLimiting`)를 적용합니다.
  - 리밋은 클라이언트 IP별로 셉니다(IPv6는 /64 프리픽스 단위, IPv4-mapped 주소는 IPv4로 정규화). 프록시·로드밸런서 뒤에서는 `ForwardedHeaders` 설정으로 X-Forwarded-For에서 실제 IP를 복원하고, 신뢰할 프록시 네트워크(`KnownNetworks`)만 받아들입니다. 그렇지 않으면 모든 요청이 프록시 IP 하나로 묶여 리밋이 서비스 전체 한도가 됩니다.
- 호스팅: DI + `ILogger` 구조화 로깅, 설정은 `IOptions<T>`, 헬스체크(`/healthz`)를 제공합니다.
- 주요 라이브러리: `Google.Protobuf` + `Grpc.Tools`(빌드 시 proto 생성), `Npgsql` + `Dapper`(ADR 0004), `StackExchange.Redis`, `Isopoh.Cryptography.Argon2`(비밀번호 Argon2id 해시, ADR 0005). (예정: `Grpc.AspNetCore`)
- 테스트: **xUnit v3** + `Microsoft.AspNetCore.Mvc.Testing`(`WebApplicationFactory`)로 엔드포인트 테스트, `tests/<Project>.Tests`.
  - DB·Valkey가 필요한 통합 테스트는 Testcontainers 팩토리(`DataStoreLoginServerFactory`)를 쓰고 클래스에 `[Trait("Category", "Integration")]`을 붙입니다(ADR 0004).
  - 러너는 Microsoft.Testing.Platform(MTP)입니다(`global.json`의 `test.runner`). 테스트 프로젝트는 `<OutputType>Exe</OutputType>`이며 `Microsoft.NET.Test.Sdk`/`xunit.runner.visualstudio`(VSTest용)는 추가하지 않습니다.
  - 테스트 안의 비동기 호출에는 `TestContext.Current.CancellationToken`을 전달합니다.

#### 4.2.1 Login Server 엔드포인트 작성 규칙 (Minimal API, [ADR 0001](docs/adr/0001-aspnetcore-minimal-api.md))
- 엔드포인트는 `Endpoints/<영역>Endpoints.cs`에 `Map<영역>Endpoints()` 확장 메서드로 정의하고 `MapGroup("/v1/<영역>")`으로 묶습니다. `Program.cs`에는 `Map...()` 호출만 둡니다.
- protobuf 엔드포인트는 `MapPost`가 아니라 **`MapProtobufPost<TRequest, TResponse>(pattern, handler)`** 로 등록합니다. Accepts/Produces 메타데이터가 항상 붙어 다른 Content-Type은 라우팅 단계에서 415로 거부됩니다.
- protobuf 요청은 매개변수 타입을 `ProtobufBody<TRequest>`로, 응답은 `ProtobufResults.Ok(...)`(`ProtobufResult<T>`)로 반환합니다. 엔드포인트 안에서 `HttpRequest.Body`를 직접 읽거나 `Parser.ParseFrom`을 호출하지 않습니다.
- 응답 코드 규약: 역직렬화 실패 400, Content-Type 불일치 415, 본문 크기 초과 413.
- 본문 크기 상한은 `RequestLimits:MaxBodyBytes` 설정을 `RequestBodyLimitMiddleware`가 강제합니다. Kestrel 전역 설정(`Kestrel:Limits`)에 의존하지 않습니다(TestServer에서 검증할 수 없고, appsettings에 적는 것만으로는 적용되지 않음).
- 설정은 섹션마다 `Options/<이름>Options.cs` 클래스(`SectionName` 상수 포함)를 두고 `AddOptions<T>().BindConfiguration(...)`으로 등록합니다. 필수 값은 `.Validate(...).ValidateOnStart()`로 시작 시점에 검증합니다.
- `/v1/debug/*` 같은 디버그 엔드포인트는 `DebugEndpoints:Enabled`(기본 `false`)가 켜졌을 때만 매핑합니다. `config/local/`에서만 켜고 `config/dev/`, `config/prod/`에서는 끕니다.
- 현재 시각이 필요하면 `DateTime.UtcNow` 대신 DI로 주입한 `TimeProvider`를 사용합니다(테스트에서 시간을 고정할 수 있도록).
- 로그는 `[LoggerMessage]` 소스 생성 메서드로 남기고, 요청 본문 내용 대신 길이·식별자 등 메타데이터만 기록합니다(§4.3). 요청마다 찍히는 로그는 `Debug` 레벨로 둡니다.
- 서비스 설정 파일은 `config/<환경>/login-server.json`이며, 경로를 필수 환경 변수 **`LOGIN_SERVER_CONFIG_FILE`** 로 받습니다(없으면 시작 실패). 환경 변수·명령줄 인자가 설정 파일보다 우선합니다. 서비스 디렉터리에 `appsettings*.json`을 두지 않습니다.
- 테스트는 `LoginServerFactory`(저장소의 `config/local/login-server.json`을 사용)를 `IClassFixture`로 씁니다. `WithWebHostBuilder`로 만든 팩토리와 `HttpClient`는 `await using`/`using`으로 정리합니다.

#### 4.2.2 더미 클라이언트 (`tools/dummy-client`)
- 기능은 `Session/ClientSession` 한 곳에만 구현하고, 대화형 명령(`Interactive/Commands`)과 시나리오(`Scenarios`)는 이를 호출만 합니다.
- 로그인 수단을 추가할 때(서버에 `/v1/auth/<수단>`이 생기면):
  1. `Network/LoginApiPaths`에 경로, `LoginApiClient`에 `PostAsync`를 쓰는 메서드를 추가합니다.
  2. `ClientSession`에 `LoginWith<수단>Async`를 추가하고, 성공 응답의 공통 필드는 `CompleteLogin`으로 넘깁니다. `Session/LoginMethod`에 값을 추가합니다.
  3. `ICommand` 구현(예: `login google`, 연동은 `link google`)을 만들어 `CommandRegistry.CreateDefault`에 등록하고, 결과 출력은 `LoginOutput`을 재사용합니다.
  4. 필요하면 `IScenario` 구현을 `ScenarioCatalog`에 등록합니다.
- 테스트는 `tests/DummyClient.Tests/Support/FakeLoginServer`(HttpMessageHandler)에 새 엔드포인트 규칙을 추가해 네트워크 없이 검증합니다. 서비스 프로젝트를 참조하지 않습니다(§2).
- 세션 토큰·게스트 비밀값은 화면에 출력하지 않습니다(§4.3). 게스트 자격 증명은 저장소 밖(`~/.mygame/dummy-client/guest-credentials.json`, 0600)에 로그인 서버 주소(경로 포함, 끝 `/`·쿼리 제외)·프로필별로 저장합니다.

### 4.3 공통
- 로그는 구조화 로그로 남기며 **토큰, 비밀번호, 개인정보를 로그에 남기지 않습니다.**
- 매직 넘버 대신 설정값 또는 명명된 상수를 사용합니다.
- 주석은 "왜"를 설명합니다. 코드를 그대로 반복하는 주석은 쓰지 않습니다.
- 요청받지 않은 대규모 리팩터링, 무관한 파일 수정은 하지 않습니다.

---

## 5. 데이터 저장소 규칙

### 5.1 PostgreSQL
- 스키마 변경은 **반드시 마이그레이션 파일**로만 합니다: `deploy/db/migrations/V<번호>__<설명>.sql` (예: `V0001__create_accounts.sql`).
- 이미 적용된(커밋된) 마이그레이션 파일은 수정하지 않고 새 파일을 추가합니다.
- 테이블/컬럼은 `snake_case`, 테이블명은 복수형(`accounts`, `characters`).
  - 식별자는 소문자만 사용하고 큰따옴표로 감싸지 않습니다(PostgreSQL은 따옴표 없는 식별자를 소문자로 처리하므로, 대문자를 쓰면 모든 쿼리에 따옴표가 필요해집니다). SQL 키워드는 대문자로 씁니다.
  - 대리 키(자동 증가 등 의미 없는 식별자) PK 칼럼은 `<단수형>_id`. 자연 키가 있는 매핑 테이블(예: `account_identities`의 `(provider, provider_subject)`)은 복합 PK를 쓸 수 있습니다.
  - 시각 칼럼은 `_at` 접미사, 불리언은 `is_`/`has_` 접두사.
  - 제약·인덱스는 이름을 명시합니다: `pk_<테이블>`, `fk_<테이블>_<칼럼>`, `ux_<테이블>_<칼럼들>`(유니크), `ix_<테이블>_<칼럼들>`, `ck_<테이블>_<설명>`.
- 상태·종류 같은 코드성 칼럼은 `smallint` + `CHECK (col IN (...))`로 저장하고, 값의 의미는 `COMMENT ON COLUMN`과 애플리케이션 enum(명시적 값 지정)에 정의합니다.
  - `0`은 미지정(protobuf의 `_UNSPECIFIED`)을 뜻하므로 저장하지 않습니다.
  - 한 번 사용한 번호는 의미를 바꾸거나 재사용하지 않습니다(§3.2와 같은 원칙).
- 시간은 `timestamptz`(UTC)로 저장합니다.
- 쿼리는 항상 **파라미터 바인딩** 사용. 문자열 연결로 SQL을 만들지 않습니다.
- 비밀번호는 Argon2id(또는 bcrypt)로 해시하여 저장합니다. 평문/가역 암호화 금지.

### 5.2 Redis
- 키 형식: `<서비스>:<도메인>:<식별자>` (예: `login:session:{token}`, `chat:channel:{id}:members`).
- 세션/캐시 키에는 **TTL을 반드시** 설정합니다.
- `KEYS *` 같은 O(N) 전체 스캔 명령을 서비스 코드에서 사용하지 않습니다(`SCAN` 사용).
- Pub/Sub 채널명도 같은 접두사 규칙을 따릅니다 (예: `chat:broadcast:{channelId}`).

---

## 6. 빌드 · 실행 · 테스트

> 아래 명령은 목표 형태입니다. 해당 설정 파일이 아직 없다면 이 형태에 맞춰 만들고, 실제와 달라지면 이 절을 갱신하세요.

### 6.1 사전 준비
- C++: 최신 Clang 또는 GCC(C++26 지원), CMake, Ninja
- .NET 10 SDK
- Docker / Docker Compose
- `protoc` 및 `grpc_cpp_plugin`(C++ 생성용; C#은 `Grpc.Tools`가 처리)

### 6.2 인프라(로컬)
```bash
cp deploy/docker/.env.example deploy/docker/.env   # 최초 1회, 값 수정 (.env는 커밋 금지)
docker compose -f deploy/docker/docker-compose.yml up -d postgres valkey
docker compose -f deploy/docker/docker-compose.yml ps   # 두 서비스가 healthy인지 확인
```

### 6.3 C++ (Gateway / Chat Server)
```bash
cmake -S . -B build/debug -G Ninja -DCMAKE_BUILD_TYPE=Debug
cmake --build build/debug
ctest --test-dir build/debug --output-on-failure
./build/debug/services/gateway-server/gateway-server
```

### 6.4 .NET (Login Server)
```bash
dotnet build MyGameServer.slnx
dotnet test --solution MyGameServer.slnx  # xUnit v3 + Microsoft.Testing.Platform (global.json에서 지정)
dotnet format MyGameServer.slnx --verify-no-changes
dotnet run --project services/login-server/src/LoginServer   # launchSettings의 local 프로필이 LOGIN_SERVER_CONFIG_FILE 지정
```
- `dotnet test`는 통합 테스트까지 돌리므로 **Docker가 켜져 있어야** 합니다. Docker 없이 단위 테스트만 돌리려면: `dotnet test --solution MyGameServer.slnx -- --filter-not-trait "Category=Integration"`
- `dotnet run` 전에 연결 문자열을 환경 변수로 넣어야 합니다(없으면 시작 실패, §7.1). 값은 `deploy/docker/.env`와 맞춥니다.
  - `ConnectionStrings__Postgres` — 예: `Host=localhost;Port=5432;Username=<postgres-user>;Password=<password>;Database=<postgres-db>`
  - `ConnectionStrings__Valkey` — 예: `localhost:6379,password=<password>`
  - dev/prod에서는 `Gateway__PublicEndpoint`(클라이언트에 알려줄 게이트웨이 주소)도 필요합니다.
  - dev/prod는 `ForwardedHeaders:Enabled`가 켜져 있으므로, 앞단 프록시·로드밸런서의 네트워크(CIDR)를 `ForwardedHeaders__KnownNetworks__0`(필요하면 `__1`, `__2` …)으로 넣어야 합니다(없으면 시작 실패). 프록시가 여러 단이면 중간 프록시 네트워크도 모두 넣고 `ForwardedHeaders__ForwardLimit`을 신뢰 프록시 단 수로 맞춥니다(기본 1).
- 마이그레이션 도구가 정해지기 전까지 로컬 DB 스키마는 `deploy/db/migrations/V*.sql`을 순서대로 `psql`로 직접 적용합니다.

### 6.4.1 더미 클라이언트
```bash
dotnet run --project tools/dummy-client/src/DummyClient                     # 대화형 모드 (기본 http://localhost:5080)
dotnet run --project tools/dummy-client/src/DummyClient -- --profile alice  # 프로필별로 게스트를 따로 저장
dotnet run --project tools/dummy-client/src/DummyClient -- --scenario guest-login --count 5 --concurrency 3
dotnet run --project tools/dummy-client/src/DummyClient -- --help
```
- 대화형 명령은 `help`로 확인합니다(`login guest [--new] [--no-terms] [--marketing]`, `login password <아이디> [--no-terms] [--marketing]`, `link password <아이디>`, `status`, `guest show`, `guest forget`, `logout`).
- 비밀번호는 명령 인자가 아니라 프롬프트로 받습니다(터미널에서는 화면에 표시하지 않음). 입력을 파이프로 넣으면 명령 다음 줄을 비밀번호로 읽습니다. 비밀번호는 로컬에 저장하지 않습니다.
- `login password`는 서버에 그 아이디의 계정이 없으면 새 계정을 만듭니다(ADR 0005). 같은 아이디로 비밀번호를 연속 5회 틀리면(local 기본값) 15분 동안 `IdentityLocked`(403)가 납니다.
- 자격 증명 파일은 잠그지 않습니다. 대화형 모드를 여러 개 동시에 띄워 동시에 새 게스트를 만들면 한쪽 저장이 사라질 수 있으니, 그럴 때는 `--credentials-file`을 따로 줍니다.
- 시나리오 봇은 게스트를 메모리에만 보관하고 자격 증명 파일에 쓰지 않습니다. 종료 코드: 0 성공, 1 실패 단계 있음(Ctrl+C 취소 포함), 2 잘못된 인자.
- Ctrl+C: 대화형 모드에서 명령 실행 중이면 그 명령만 취소하고 셸로 돌아오며(새 게스트 비밀값 저장은 끝까지 마침), 입력 대기 중이면 종료합니다. 시나리오 모드는 그때까지 끝난 단계만 요약하고 종료합니다. 취소가 끝나지 않으면 Ctrl+C를 한 번 더 눌러 강제로 끝냅니다(새 게스트 비밀값을 저장하는 중이면 저장이 끝날 때까지 미룹니다). 서버가 게스트를 만든 뒤 응답을 받는 도중에 취소하면 그 게스트는 비밀값 없이 서버에만 남습니다.
- 자격 증명 파일에서 현재 프로필 항목이 잘못됐다고 나오면 `guest forget`으로 지우거나 파일을 직접 고칩니다. 다른 프로필의 잘못된 항목은 현재 프로필에 영향을 주지 않습니다.
- 실패한 로그인 시도 뒤에는 이전 세션을 버리므로 `status`는 "로그인하지 않음"을 보여 줍니다. `--timeout-seconds`는 최대 3600입니다.
- 로그인 서버의 IP별 레이트 리밋(`RateLimiting:Login`, local 기본 분당 30회)을 넘기면 429가 납니다. `guest-login`은 봇당 2회 요청합니다.

### 6.5 전체 컨테이너 실행
```bash
docker compose -f deploy/docker/docker-compose.yml up --build
```

### 6.6 테스트 원칙
- 새 기능/버그 수정에는 테스트를 함께 추가합니다. 버그 수정은 재현 테스트를 먼저 작성합니다.
- 단위 테스트는 외부 의존(DB, Redis, 네트워크) 없이 실행 가능해야 합니다.
- 통합 테스트는 Docker로 띄운 PostgreSQL/Redis를 사용하며 별도로 구분합니다.
- `skip`/`only` 처리된 테스트, 빈 테스트, TODO 스텁은 "완료"로 간주하지 않습니다.

---

## 7. 설정 · 보안

### 7.1 민감 정보 하드코딩 절대 금지

다음 값은 **어떤 경우에도 실제 값을 그대로 작성하지 않습니다.** 예외는 없으며, 사용자가 값을 알려주더라도 코드에 직접 넣지 않고 환경 변수로 받도록 작성합니다.

| 금지 대상 | 예시 |
|---|---|
| 환경 파일 내용 | `.env`, `.env.*`의 실제 값 |
| 비밀 키·자격 증명 | 비밀번호, API 키, 토큰 서명 키(JWT secret 등), 암호화 키, 개인 키, 인증서(`*.pem`, `*.pfx`, `*.key`) |
| 접속 정보 | 실제 DB/Redis 연결 문자열, 계정명·비밀번호가 포함된 URL |
| 네트워크 주소 | 실제 서버·클라우드·사내망의 IP 주소, 호스트명, 도메인, 그리고 이들과 묶인 엔드포인트(`host:port`) |

적용 범위: 소스 코드, 설정 파일(`appsettings*.json`, CMake 옵션 등), `Dockerfile`, `docker-compose.yml`, 스크립트, 테스트 코드, 주석, 문서, 커밋 메시지, PR 본문, 로그 출력 — **저장소에 들어가거나 외부로 출력되는 모든 곳**.

작성 방법:
- 값은 **환경 변수**로 주입하고, 코드에는 변수 이름만 둡니다. (C#: `IConfiguration`/`IOptions<T>`, C++: 설정 로더를 통한 환경 변수 조회)
- 필요한 변수 목록은 `.env.example`에 **이름과 자리표시자만** 적습니다. (예: `POSTGRES_PASSWORD=change-me`, `REDIS_HOST=<redis-host>`)
- Compose에서는 `${VAR}` 치환과 `env_file`을 사용합니다.
- 필수 값이 없으면 기본값으로 대체하지 말고 **시작 시점에 명확한 에러로 실패**하게 합니다.

허용되는 예외 (로컬 개발 한정, 비밀이 아닌 값):
- 루프백 주소 `localhost`, `127.0.0.1`, `::1`, 바인딩용 `0.0.0.0`
- Docker Compose 내부 서비스명 (`postgres`, `redis`, `login-server` 등)
- 서비스가 리슨할 **포트 번호 자체** (예: 게이트웨이 `7000`). 비밀이 아니므로 `config/<환경>/`에 둘 수 있습니다. 단, 실제 운영 서버의 주소와 묶인 엔드포인트(`<실제 호스트>:<포트>`)는 위 금지 대상입니다.
- 테스트 전용으로 명백히 가짜인 값 (예: `test-secret-do-not-use`)

발견·사고 시:
- 작업 중 하드코딩된 민감 정보를 발견하면 그 값을 출력하거나 인용하지 말고, **파일 위치만** 사용자에게 알립니다.
- 민감 정보가 커밋되었다면 파일에서 지우는 것만으로는 부족합니다(히스토리에 남음). 사용자에게 알리고 **해당 키·비밀번호 교체(rotation)** 를 권고합니다. 히스토리 재작성은 사용자 확인 후에만 합니다.

### 7.2 기타 보안 규칙

- 외부 입력(HTTP 바디, TCP 패킷)은 크기·형식·범위를 검증합니다. 역직렬화 실패는 연결 종료/에러 응답으로 처리합니다.
- 로그인 시도에는 레이트 리밋을 적용합니다 (§4.2).
- 내부 gRPC 포트는 외부에 노출하지 않습니다(Compose 네트워크 내부 전용).

---

## 8. Docker 배포 규칙

- 서비스마다 `deploy/docker/<service>.Dockerfile`(또는 서비스 디렉터리 내 `Dockerfile`)을 두고 **멀티 스테이지 빌드**를 사용합니다.
  - C++: 빌드 이미지에서 컴파일 → 경량 런타임 이미지로 바이너리만 복사.
  - .NET: `sdk` 이미지에서 `dotnet publish` → `aspnet`/`runtime` 이미지로 복사.
- 컨테이너는 non-root 사용자로 실행합니다.
- 설정은 환경 변수로 주입하고, 헬스체크를 정의합니다.
- 이미지 태그는 `latest`에만 의존하지 않고 버전/커밋 해시를 함께 사용합니다.
- 현재는 **로컬 빌드 → 로컬 Compose 테스트**가 기본입니다. CI/레지스트리 도입은 §0 결정 후 진행합니다.

---

## 9. Git 워크플로

### 9.1 브랜치 (Git Flow + GitHub Flow 혼합)
| 브랜치 | 분기 원천 | 병합 대상 | 비고 |
|---|---|---|---|
| `master` | — | — | 안정/배포 버전, 릴리스 태그 `vX.Y.Z` |
| `develop` | `master` | — | 통합 브랜치 |
| `feature/<짧은-설명>` | `develop` | `develop` (PR) | 짧게 유지 |
| `fix/<짧은-설명>` | `develop` | `develop` (PR) | |
| `release/<버전>` | `develop` | `master` + `develop` | 필요 시에만 |
| `hotfix/<짧은-설명>` | `master` | `master` + `develop` | 긴급 수정 |

- `master`, `develop`에 **직접 커밋/푸시하지 않습니다.** 모든 변경은 PR을 거칩니다.
- 작업 브랜치는 작고 짧게 유지하고, 병합 전 대상 브랜치를 최신으로 반영합니다.
- 에이전트는 사용자가 요청하지 않는 한 **커밋·푸시·PR 생성·병합을 하지 않습니다.** force push, 히스토리 재작성도 금지입니다.

### 9.2 커밋 메시지 (Conventional Commits)
```
<type>(<scope>): <요약>

<본문: 무엇을, 왜>
```
- `type`: `feat`, `fix`, `refactor`, `perf`, `test`, `docs`, `build`, `ci`, `chore`
- `scope`: `login`, `gateway`, `chat`, `proto`, `libs`, `deploy`, `db`, `docs` 등
- 예: `feat(chat): 채널 입장/퇴장 패킷 처리 추가`

### 9.3 PR
- 제목은 커밋 규칙과 동일한 형식.
- 본문: 변경 요약, 변경 이유, 테스트 방법/결과, proto·DB 스키마 변경 여부.
- proto 또는 DB 마이그레이션 변경이 있으면 PR 본문에 명시합니다.

### 9.4 병합 (Merge)

| PR 방향 | 병합 방식 | 이유 |
|---|---|---|
| `feature/*`, `fix/*` → `develop` | **Squash and merge** | `develop` 히스토리를 "PR 1개 = 커밋 1개"로 유지 |
| `release/*` → `master` | **Create a merge commit** | 릴리스 경계를 히스토리에 남김 |
| `develop` → `master` (`release/*` 없이 배포할 때) | **Create a merge commit** | 위와 동일 |
| `hotfix/*` → `master`, `develop` | **Create a merge commit** | 양쪽 브랜치에 같은 수정이 들어갔음을 추적 |

Squash 병합 메시지 형식:
```
<type>(<scope>): <요약> (#<PR 번호>)

- 핵심 변경 1
- 핵심 변경 2
```
- 제목은 PR 제목(§9.3)에 PR 번호를 붙입니다.
- 본문은 GitHub이 자동으로 나열한 개별 커밋 메시지를 그대로 두지 말고 핵심 변경만 요약합니다. 리뷰 수정 같은 작업 과정은 쓰지 않습니다.
- Merge commit 메시지는 GitHub 기본값(`Merge pull request #N from ...`)을 유지하고, 본문에 릴리스 버전이나 핫픽스 요약을 적습니다.

병합 전후 규칙:
- 병합 전: 리뷰 지적 사항이 반영되었고, 대상 브랜치와 충돌이 없어야 합니다.
- 병합 시: 커밋 작성자 이메일이 개인 계정인지 확인합니다.
- 병합 후: 작업 브랜치(`feature/*`, `fix/*`, `hotfix/*`, `release/*`)는 삭제합니다. Squash된 브랜치는 재사용하지 않고, 다음 작업은 최신 `develop`에서 새 브랜치를 만들어 시작합니다.
- 에이전트는 사용자가 요청한 경우에만 병합하며(§9.1), 위 방식과 메시지 형식을 따릅니다.

---

## 10. 에이전트 작업 원칙

1. **먼저 읽고, 그다음 수정**: 관련 코드·proto·설정을 확인하고 기존 패턴을 따릅니다.
2. **범위 유지**: 요청된 작업만 수행합니다. 개선점이 보이면 수정하지 말고 제안합니다.
3. **미확정 사항은 결정하지 않기**: §0의 항목은 사용자 확인 없이 선택하지 않습니다.
4. **계약 변경 주의**: proto, DB 스키마, Redis 키 형식, 패킷 프레이밍 변경은 영향 범위를 설명하고 확인을 받습니다.
5. **검증 후 보고**: 빌드·테스트를 실제로 실행한 결과로 완료를 판단합니다. 실행하지 못했다면 그렇다고 명확히 보고합니다.
6. **비밀 정보 보호**: `.env`, 키, 인증서 등을 읽어 출력하거나 커밋하지 않으며, 환경 파일 내용·비밀 키·실제 IP/호스트를 코드에 절대 그대로 작성하지 않습니다 (§7.1).
7. **파괴적 작업 금지**: 데이터 삭제, `docker compose down -v`, 마이그레이션 롤백, `git reset --hard` 등은 사용자 확인 후에만.
8. **문서 동기화**: 구조·명령·결정이 바뀌면 README.md / AGENTS.md / ADR을 함께 갱신합니다.
9. **학습용 상세 보고**: 저장소 소유자는 이 프로젝트로 서버 개발을 학습 중입니다. 작업을 마치면 결과만 나열하지 말고 다음을 포함해 설명합니다.
   - 추가·변경한 파일마다 **역할**과 **왜 그렇게 만들었는지**(대안이 있었다면 왜 이쪽을 골랐는지)
   - 요청이 처리되는 **흐름**(어떤 코드가 어떤 순서로 실행되는지)
   - 작업 중 부딪힌 문제와 원인, 해결 과정 (오류 메시지 포함)
   - 사용자가 **직접 실행해 볼 수 있는 명령**과 기대 결과
   - 처음 등장한 개념·용어(예: CPM, MTP, Minimal API 바인딩)는 짧게 풀어서 설명

### 완료 기준 (Definition of Done)
- [ ] 관련 서비스가 경고 없이 빌드된다
- [ ] 새/변경 로직에 대한 테스트가 있고 통과한다
- [ ] 포맷터(clang-format / dotnet format) 검증을 통과한다
- [ ] proto·DB·설정 변경 시 영향받는 모든 서비스가 빌드된다
- [ ] TODO 스텁, 비활성화된 테스트가 없다
- [ ] 비밀 값·환경 파일 내용·실제 IP/호스트가 하드코딩되어 있지 않다 (§7.1)
- [ ] 필요한 문서(README / AGENTS / ADR)가 갱신되었다
