using System.Diagnostics;
using System.Text;

namespace WowForeverLauncher.Core.Server;

/// <summary>
/// The <c>mysql</c> command line client with the login of a conf's <c>LoginDatabaseInfo</c> ("host;port;user;password;database"). The
/// password goes in a private option file, the only one read (<c>--defaults-file</c> must come first): MYSQL_PWD is gone in newer
/// clients, a password on the command line is visible to other programs, and a stray my.ini must not change the login. Used for the
/// realm list address, the untested builds' rows and the GM accounts.
/// </summary>
public static class MysqlCli
{
    public sealed record Login(string Host, string Port, string User, string Password, string Database);

    public sealed record Result(int ExitCode, string Output, string Errors);

    /// <summary>The login of a "host;port;user;password;database" text (quotes around it allowed); null when it is not one.</summary>
    public static Login? ParseLogin(string? info)
    {
        var parts = info?.Trim().Trim('"').Split(';');
        return parts is { Length: >= 5 } ? new Login(parts[0], parts[1], parts[2], parts[3], parts[4]) : null;
    }

    /// <summary>A [client] option file with the password, quoted and escaped as MySQL option files read it.</summary>
    public static string OptionFile(string password) =>
        "[client]\npassword=\"" + password.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"\n";

    /// <summary>
    /// Runs <paramref name="sql"/> in the login's database: <c>--defaults-file</c>, the host and port (or <c>--socket</c> for host "."),
    /// <c>-u</c>, <paramref name="flags"/>, the database, <c>-e</c>. Throws <see cref="System.ComponentModel.Win32Exception"/> when the
    /// program cannot be started.
    /// </summary>
    public static async Task<Result> RunAsync(string program, Login login, IEnumerable<string> flags, string sql, CancellationToken cancel = default)
    {
        var options = Path.Combine(Path.GetTempPath(), $"forever-mysql-{Guid.NewGuid():N}.cnf");
        var create = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
            create.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;   // only this user can read the password
        try
        {
            using (var writer = new StreamWriter(options, Encoding.ASCII, create))
                writer.Write(OptionFile(login.Password));
            var start = new ProcessStartInfo(program) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add($"--defaults-file={options}");
            if (login.Host == ".")
            {
                start.ArgumentList.Add($"--socket={login.Port}");
            }
            else
            {
                start.ArgumentList.Add("-h");
                start.ArgumentList.Add(login.Host);
                start.ArgumentList.Add("-P");
                start.ArgumentList.Add(login.Port);
            }
            start.ArgumentList.Add("-u");
            start.ArgumentList.Add(login.User);
            foreach (var flag in flags)
                start.ArgumentList.Add(flag);
            start.ArgumentList.Add(login.Database);
            start.ArgumentList.Add("-e");
            start.ArgumentList.Add(sql);

            using var process = Process.Start(start) ?? throw new InvalidOperationException("mysql did not start.");
            var output = process.StandardOutput.ReadToEndAsync(cancel);
            var errors = process.StandardError.ReadToEndAsync(cancel);
            await process.WaitForExitAsync(cancel);
            return new Result(process.ExitCode, await output, await errors);
        }
        finally
        {
            try
            {
                File.Delete(options);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
