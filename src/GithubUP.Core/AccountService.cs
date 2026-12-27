using System.Text;
using System.Text.Json;

namespace GithubUP.Core;

public sealed class AccountInfo
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Login { get; set; } = string.Empty;
    public string TokenTail { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

internal sealed class AccountRecord
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Login { get; set; } = string.Empty;
    public string TokenTail { get; set; } = string.Empty;
    public string Token { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>账号的增删改与 DPAPI 读写。令牌只在本进程内存中解密，界面只拿得到后四位。</summary>
public sealed class AccountService
{
    private readonly string _path;
    private readonly object _sync = new();
    private List<AccountRecord>? _cache;

    public AccountService(string? path = null)
    {
        _path = path ?? AppPaths.AccountsFile;
    }

    public event Action? Changed;

    /// <summary>读取失败时的原因（例如 accounts.bin 损坏或来自别的 Windows 用户）。</summary>
    public string? LoadError { get; private set; }

    public IReadOnlyList<AccountInfo> Accounts
    {
        get
        {
            lock (_sync)
            {
                return LoadUnsafe().Select(ToInfo).ToList();
            }
        }
    }

    public AccountInfo? Default
    {
        get
        {
            lock (_sync)
            {
                var list = LoadUnsafe();
                return list.Count == 0 ? null : ToInfo(list.FirstOrDefault(a => a.IsDefault) ?? list[0]);
            }
        }
    }

    public AccountInfo Add(string displayName, string token, string login)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ArgumentException("令牌不能为空。", nameof(token));
        }

        if (string.IsNullOrWhiteSpace(login))
        {
            throw new ArgumentException("登录名不能为空。", nameof(login));
        }

        token = token.Trim();
        lock (_sync)
        {
            var list = LoadUnsafe();
            if (LoadError is not null)
            {
                throw new InvalidOperationException(LoadError);
            }

            // 同一令牌重复添加时更新已有账号，不产生重复项。
            var existing = list.FirstOrDefault(a => a.Token == token);
            if (existing is not null)
            {
                existing.DisplayName = string.IsNullOrWhiteSpace(displayName) ? login : displayName.Trim();
                existing.Login = login;
                existing.TokenTail = Tail(token);
                SaveUnsafe(list);
                Changed?.Invoke();
                return ToInfo(existing);
            }

            var record = new AccountRecord
            {
                Id = Guid.NewGuid().ToString("N")[..12],
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? login : displayName.Trim(),
                Login = login,
                TokenTail = Tail(token),
                Token = token,
                IsDefault = list.Count == 0,
                CreatedAt = DateTimeOffset.Now,
            };
            list.Add(record);
            SaveUnsafe(list);
            Changed?.Invoke();
            return ToInfo(record);
        }
    }

    public void Remove(string id)
    {
        lock (_sync)
        {
            var list = LoadUnsafe();
            var removed = list.FirstOrDefault(a => a.Id == id);
            if (removed is null)
            {
                return;
            }

            list.Remove(removed);
            if (removed.IsDefault && list.Count > 0)
            {
                list[0].IsDefault = true;
            }

            SaveUnsafe(list);
        }

        Changed?.Invoke();
    }

    public void SetDefault(string id)
    {
        lock (_sync)
        {
            var list = LoadUnsafe();
            if (list.All(a => a.Id != id))
            {
                return;
            }

            foreach (var a in list)
            {
                a.IsDefault = a.Id == id;
            }

            SaveUnsafe(list);
        }

        Changed?.Invoke();
    }

    /// <summary>只在任务执行时使用；任何界面、日志与回环响应都不得输出此值。</summary>
    public string? GetToken(string id)
    {
        lock (_sync)
        {
            return LoadUnsafe().FirstOrDefault(a => a.Id == id)?.Token;
        }
    }

    /// <summary>按指定账号或默认账号取回登录名与令牌；没有可用账号时给出可预期的失败。</summary>
    public (AccountInfo Info, string Token) Resolve(string? accountId)
    {
        lock (_sync)
        {
            var list = LoadUnsafe();
            if (LoadError is not null)
            {
                throw new UploadException("account_error", LoadError);
            }

            AccountRecord? record = null;
            if (!string.IsNullOrWhiteSpace(accountId))
            {
                record = list.FirstOrDefault(a => a.Id == accountId);
                if (record is null)
                {
                    throw new UploadException("no_account", "指定的账号不存在，请到「账号」页重新选择。");
                }
            }
            else
            {
                record = list.FirstOrDefault(a => a.IsDefault) ?? list.FirstOrDefault();
            }

            if (record is null)
            {
                throw new UploadException("no_account", "还没有可用的 GitHub 账号。请先到「账号」页添加令牌并测试连接。");
            }

            return (ToInfo(record), record.Token);
        }
    }

    private List<AccountRecord> LoadUnsafe()
    {
        if (_cache is not null)
        {
            return _cache;
        }

        LoadError = null;
        if (!File.Exists(_path))
        {
            _cache = new List<AccountRecord>();
            return _cache;
        }

        try
        {
            var blob = File.ReadAllBytes(_path);
            var plain = Dpapi.Unprotect(blob);
            try
            {
                var json = Encoding.UTF8.GetString(plain);
                var list = JsonSerializer.Deserialize<List<AccountRecord>>(json, JsonStore.Options) ?? new List<AccountRecord>();
                foreach (var a in list)
                {
                    if (string.IsNullOrEmpty(a.Id))
                    {
                        a.Id = Guid.NewGuid().ToString("N")[..12];
                    }

                    a.TokenTail = Tail(a.Token);
                }

                if (list.Count > 0 && list.All(a => !a.IsDefault))
                {
                    list[0].IsDefault = true;
                }

                _cache = list;
            }
            finally
            {
                Array.Clear(plain);
            }
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException or IOException)
        {
            LoadError = "账号文件无法读取或解密：" + ex.Message + " 如果它来自另一个 Windows 用户，请删除后重新添加账号。";
            _cache = new List<AccountRecord>();
        }

        return _cache;
    }

    private void SaveUnsafe(List<AccountRecord> list)
    {
        AppPaths.EnsureDataDirs();
        var json = JsonSerializer.Serialize(list, JsonStore.Options);
        var plain = Encoding.UTF8.GetBytes(json);
        try
        {
            var blob = Dpapi.Protect(plain);
            var dir = Path.GetDirectoryName(_path) ?? ".";
            Directory.CreateDirectory(dir);
            var tmp = _path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            File.WriteAllBytes(tmp, blob);
            File.Move(tmp, _path, overwrite: true);
            _cache = list;
        }
        finally
        {
            Array.Clear(plain);
        }
    }

    private static string Tail(string token) => token.Length <= 4 ? token : token[^4..];

    private static AccountInfo ToInfo(AccountRecord a) => new()
    {
        Id = a.Id,
        DisplayName = a.DisplayName,
        Login = a.Login,
        TokenTail = a.TokenTail,
        IsDefault = a.IsDefault,
        CreatedAt = a.CreatedAt,
    };
}
