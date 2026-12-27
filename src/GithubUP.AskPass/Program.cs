// GithubUP.AskPass — 一次性的 GIT_ASKPASS 辅助程序。
// Git 在本次推送/拉取子进程中调用它，凭据只经由环境变量传入，不落盘、不出现在命令行。
using System.Text;

Console.OutputEncoding = new UTF8Encoding(false);
var prompt = args.Length > 0 ? args[0] : string.Empty;
var token = Environment.GetEnvironmentVariable("GITHUBUP_GIT_TOKEN");
var username = Environment.GetEnvironmentVariable("GITHUBUP_GIT_USERNAME");
if (string.IsNullOrEmpty(token))
{
    return 1;
}

if (!string.IsNullOrEmpty(username) &&
    (prompt.Contains("username", StringComparison.OrdinalIgnoreCase) ||
     prompt.Contains("user", StringComparison.OrdinalIgnoreCase) && !prompt.Contains("password", StringComparison.OrdinalIgnoreCase)))
{
    Console.Out.WriteLine(username);
}
else
{
    Console.Out.WriteLine(token);
}

return 0;
