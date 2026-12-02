using System.Text.Json;

namespace MyGame.DummyClient.Session;

/// <summary>
/// 게스트 자격 증명을 로컬 JSON 파일에 저장한다. 다음 실행에서도 같은 게스트로 재로그인할 수 있게 하기 위해서다.
/// </summary>
/// <remarks>
/// <para>
/// 값은 로그인 서버 주소별로 나눠 저장한다. 로컬 서버에서 만든 게스트는 dev 서버 DB에 없으므로, 섞이면 엉뚱한 서버에 보내 401만 받게 된다.
/// </para>
/// <para>
/// 파일에는 비밀값이 들어 있으므로 저장소 밖(사용자 홈)을 기본 위치로 쓰고, Unix에서는 소유자만 읽을 수 있게(0600) 만든다.
/// 이 형식은 서버와 주고받는 메시지가 아니라 이 도구만 읽는 로컬 파일이므로 protobuf 스키마(AGENTS.md §1.2)로 만들지 않았다.
/// </para>
/// <para>
/// 파일 잠금은 하지 않는다. 대화형 모드 여러 개가 같은 파일에 "동시에" 새 게스트를 저장하면 한쪽 변경이 사라질 수 있으므로,
/// 동시에 여러 개를 띄울 때는 <c>--credentials-file</c>을 따로 주거나 로그인을 번갈아 한다.
/// </para>
/// </remarks>
public sealed class FileGuestCredentialStore(string filePath, Uri loginServer) : IGuestCredentialStore
{
    private const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode OwnerOnlyDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    // 쿼리·프래그먼트를 떼어 낸 "scheme://host:port/path"를 끝 '/' 없이 키로 쓴다.
    // 경로까지 넣는 이유: 한 호스트에서 '/dev/', '/qa/'처럼 경로로 환경을 나누면 서로 다른 서버(다른 DB)이기 때문이다.
    // 끝 '/'를 떼므로 'http://localhost:5080'과 'http://localhost:5080/'은 같은 키가 된다.
    private readonly string _serverKey = loginServer.GetLeftPart(UriPartial.Path).TrimEnd('/');

    /// <summary>기본 저장 위치: <c>~/.mygame/dummy-client/guest-credentials.json</c>.</summary>
    public static string DefaultFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".mygame", "dummy-client", "guest-credentials.json");

    public string FilePath => filePath;

    public async Task<GuestCredential?> FindAsync(string profile, CancellationToken cancellationToken)
    {
        var file = await LoadAsync(cancellationToken);
        if (!file.Servers.TryGetValue(_serverKey, out var profiles) || !profiles.TryGetValue(profile, out var entry))
        {
            return null;
        }

        // 항목 검사는 조회한 프로필에만 한다. 다른 프로필의 항목이 잘못됐다고 이 프로필까지 막을 이유는 없고,
        // 잘못된 항목은 'guest forget'(RemoveAsync)이나 새로 저장(SaveAsync)으로 덮어 고칠 수 있다.
        if (entry is null || string.IsNullOrEmpty(entry.GuestId) || string.IsNullOrEmpty(entry.GuestSecret))
        {
            throw new InvalidDataException(
                $"자격 증명 파일을 읽을 수 없습니다: {filePath} (servers.{_serverKey}.{profile} 의 guestId 또는 guestSecret 값이 없습니다. "
                + "'guest forget'으로 지우거나 파일을 고치세요)");
        }

        return new GuestCredential(entry.GuestId, entry.GuestSecret);
    }

    public async Task SaveAsync(string profile, GuestCredential credential, CancellationToken cancellationToken)
    {
        var file = await LoadAsync(cancellationToken);
        if (!file.Servers.TryGetValue(_serverKey, out var profiles))
        {
            profiles = new Dictionary<string, CredentialEntry>(StringComparer.Ordinal);
            file.Servers[_serverKey] = profiles;
        }

        profiles[profile] = new CredentialEntry { GuestId = credential.GuestId, GuestSecret = credential.GuestSecret };
        await WriteAsync(file, cancellationToken);
    }

    public async Task<bool> RemoveAsync(string profile, CancellationToken cancellationToken)
    {
        var file = await LoadAsync(cancellationToken);
        if (!file.Servers.TryGetValue(_serverKey, out var profiles) || !profiles.Remove(profile))
        {
            return false;
        }

        if (profiles.Count == 0)
        {
            file.Servers.Remove(_serverKey);
        }

        await WriteAsync(file, cancellationToken);
        return true;
    }

    private async Task<CredentialFile> LoadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
        {
            return new CredentialFile();
        }

        CredentialFile? file;
        try
        {
            await using var stream = File.OpenRead(filePath);
            file = await JsonSerializer.DeserializeAsync<CredentialFile>(stream, _jsonOptions, cancellationToken);
        }
        catch (JsonException ex)
        {
            // 깨진 파일을 "저장된 값 없음"으로 보고 넘어가면 다음 저장 때 다른 프로필의 비밀값까지 덮어써 잃는다.
            // 그래서 읽기를 멈추고 경로를 알려 사용자가 직접 고치거나 지우게 한다.
            throw new InvalidDataException($"자격 증명 파일을 읽을 수 없습니다: {filePath} ({ex.Message})", ex);
        }

        // JSON 문법은 맞아도 손으로 고치다 구조가 null이 될 수 있다. 그대로 쓰면 NullReferenceException이 나므로
        // 문법 오류와 같은 방식으로 경로를 알려 준다. 항목 하나하나의 값은 조회할 때(FindAsync) 검사한다.
        if (FindStructureError(file) is { } error)
        {
            throw new InvalidDataException($"자격 증명 파일을 읽을 수 없습니다: {filePath} ({error})");
        }

        return file!;
    }

    private static string? FindStructureError(CredentialFile? file)
    {
        if (file?.Servers is null)
        {
            return "servers 값이 없습니다";
        }

        foreach (var (server, profiles) in file.Servers)
        {
            if (profiles is null)
            {
                return $"servers.{server} 값이 없습니다";
            }
        }

        return null;
    }

    private async Task WriteAsync(CredentialFile file, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath))!;
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(directory, OwnerOnlyDirectory);
        }

        // 임시 파일에 다 쓴 뒤 교체한다. 쓰는 도중 종료돼도 기존 파일(다른 프로필의 비밀값)이 깨지지 않는다.
        // 임시 파일 이름은 매번 새로 만들고 CreateNew로 연다. 남아 있던 파일을 재사용하면 그 파일의 (더 느슨한) 권한이 유지되고,
        // 같은 이름을 쓰는 다른 프로세스와 한 파일에 섞여 쓰일 수 있기 때문이다.
        var tempPath = $"{filePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = OwnerOnlyFile;
        }

        try
        {
            await using (var stream = new FileStream(tempPath, options))
            {
                await JsonSerializer.SerializeAsync(stream, file, _jsonOptions, cancellationToken);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, filePath, overwrite: true);
        }
        finally
        {
            File.Delete(tempPath);
        }
    }

    private sealed class CredentialFile
    {
        public Dictionary<string, Dictionary<string, CredentialEntry>> Servers { get; set; } = new(StringComparer.Ordinal);
    }

    private sealed class CredentialEntry
    {
        public string GuestId { get; set; } = "";

        public string GuestSecret { get; set; } = "";
    }
}
