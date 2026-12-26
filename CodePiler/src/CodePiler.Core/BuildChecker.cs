using System.Diagnostics;
using System.Text.RegularExpressions;

namespace CodePiler.Core;

public record BuildResult(bool Ok, List<string> Errors);

static partial class BuildChecker
{
    [GeneratedRegex(@"^(.*?)\((\d+),\d+\): error (\w+): (.*?)( \[.*\])?$")]
    private static partial Regex ErrorLine();

    public static async Task<BuildResult> Build(string sln, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(sln)
        };
        foreach (var a in new[] { "build", sln, "--nologo", "-v", "q", "-nodeReuse:false", "-p:NoWarn=*" }) psi.ArgumentList.Add(a);
        psi.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";

        Process p;
        try { p = Process.Start(psi); }
        catch (System.ComponentModel.Win32Exception) { return new(false, ["dotnet SDK isn't installed, can't test the build"]); }

        using (p)
        {
            using var stop = ct.Register(() => { try { p.Kill(true); } catch (InvalidOperationException) { } });
            var err = p.StandardError.ReadToEndAsync(CancellationToken.None);
            string text = await p.StandardOutput.ReadToEndAsync(CancellationToken.None) + await err;
            await p.WaitForExitAsync(CancellationToken.None);
            ct.ThrowIfCancellationRequested();

            var errors = new List<string>();
            foreach (var line in text.Split('\n').Select(l => l.Trim()).Where(l => l.Contains("error ")).Distinct())
            {
                var m = ErrorLine().Match(line);
                errors.Add(m.Success ? $"{Path.GetFileName(m.Groups[1].Value)}:{m.Groups[2].Value} {m.Groups[3].Value} {m.Groups[4].Value}" : line);
            }
            return new(p.ExitCode == 0, errors);
        }
    }
}
