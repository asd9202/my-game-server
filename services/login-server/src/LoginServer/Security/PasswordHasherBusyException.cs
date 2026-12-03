namespace MyGame.LoginServer.Security;

/// <summary>
/// 해시 차례를 기다리는 시간이 상한(<c>PasswordHashing:MaxQueueWaitMilliseconds</c>)을 넘었다.
/// 요청이 몰린 일시적 상태이므로 엔드포인트가 429(RATE_LIMITED)로 바꿔 "잠시 후 다시 시도"를 알린다.
/// 해시는 DB에 쓰기 전에 계산하므로, 이 예외로 끝난 요청은 아무것도 바꾸지 않은 상태다.
/// </summary>
public sealed class PasswordHasherBusyException()
    : Exception("비밀번호 해시 대기 시간이 상한을 넘었습니다.");
