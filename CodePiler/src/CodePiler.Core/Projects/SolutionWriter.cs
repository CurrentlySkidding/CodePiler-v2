using System.Text;

namespace CodePiler.Core.Projects;

public record SolutionProject(string Name, string RelativePath, Guid Id);

static class SolutionWriter
{
    const string CsSdk = "{9A19103F-16F7-4668-BE54-9A1E7A4F7556}";

    public static void Write(string path, IReadOnlyList<SolutionProject> projects)
    {
        var sb = new StringBuilder();
        sb.AppendLine();
        sb.AppendLine("Microsoft Visual Studio Solution File, Format Version 12.00");
        sb.AppendLine("# Visual Studio Version 17");
        sb.AppendLine("VisualStudioVersion = 17.0.31903.59");
        sb.AppendLine("MinimumVisualStudioVersion = 10.0.40219.1");
        foreach (var p in projects)
        {
            sb.AppendLine($"Project(\"{CsSdk}\") = \"{p.Name}\", \"{p.RelativePath}\", \"{Id(p)}\"");
            sb.AppendLine("EndProject");
        }
        sb.AppendLine("Global");
        sb.AppendLine("\tGlobalSection(SolutionConfigurationPlatforms) = preSolution");
        sb.AppendLine("\t\tDebug|Any CPU = Debug|Any CPU");
        sb.AppendLine("\t\tRelease|Any CPU = Release|Any CPU");
        sb.AppendLine("\tEndGlobalSection");
        sb.AppendLine("\tGlobalSection(ProjectConfigurationPlatforms) = postSolution");
        foreach (var p in projects)
            foreach (var cfg in new[] { "Debug", "Release" })
            {
                sb.AppendLine($"\t\t{Id(p)}.{cfg}|Any CPU.ActiveCfg = {cfg}|Any CPU");
                sb.AppendLine($"\t\t{Id(p)}.{cfg}|Any CPU.Build.0 = {cfg}|Any CPU");
            }
        sb.AppendLine("\tEndGlobalSection");
        sb.AppendLine("\tGlobalSection(SolutionProperties) = preSolution");
        sb.AppendLine("\t\tHideSolutionNode = FALSE");
        sb.AppendLine("\tEndGlobalSection");
        sb.AppendLine("EndGlobal");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    static string Id(SolutionProject p) => p.Id.ToString("B").ToUpperInvariant();
}
