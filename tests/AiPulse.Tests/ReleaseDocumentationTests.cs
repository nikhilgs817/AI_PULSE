using System.Text.RegularExpressions;
using Xunit;

namespace AiPulse.Tests;

/// <summary>A release cannot be built without its documentation.</summary>
public sealed class ReleaseDocumentationTests
{
    static readonly string Root=FindRoot();
    static string FindRoot()
    {
        for(var d=new DirectoryInfo(AppContext.BaseDirectory);d!=null;d=d.Parent)if(File.Exists(Path.Combine(d.FullName,"commandcenter.json")))return d.FullName;
        throw new DirectoryNotFoundException("Repository root");
    }
    static string Read(string file)=>File.ReadAllText(Path.Combine(Root,file)).ReplaceLineEndings("\n");

    [Fact]
    public void CurrentVersionIsDocumented()
    {
        string version=Regex.Match(Read("src/AiPulse/AiPulse.csproj"),"<Version>([^<]+)</Version>").Groups[1].Value;
        var entry=Regex.Match(Read("CHANGELOG.md"),$@"^## {Regex.Escape(version)} - \d{{4}}-\d\d-\d\d.*?(?=^## )",RegexOptions.Multiline|RegexOptions.Singleline);
        Assert.True(entry.Success,"CHANGELOG.md needs a dated entry for "+version);
        Assert.Contains("**Why.**",entry.Value);
        Assert.Contains("**Not done.**",entry.Value);
        string readme=Read("README.md");
        Assert.Matches($@"(?m)^\| \[?{Regex.Escape(version)}\b",readme[readme.LastIndexOf("\n## ",StringComparison.Ordinal)..]);
        Assert.StartsWith("\n## Release revision history",readme[readme.LastIndexOf("\n## ",StringComparison.Ordinal)..]);
    }

    [Fact]
    public void DocumentationLinksResolve()
    {
        var files=Directory.EnumerateFiles(Root,"*.md").Concat(Directory.EnumerateFiles(Path.Combine(Root,"docs"),"*.md",SearchOption.AllDirectories));
        var broken=from file in files from Match link in Regex.Matches(File.ReadAllText(file),@"\]\(([^)#\s]+)(?:#[^)]*)?\)")
            let target=Uri.UnescapeDataString(link.Groups[1].Value)
            where !Regex.IsMatch(target,@"^\w+:")&&!Path.Exists(Path.Combine(Path.GetDirectoryName(file)!,target))
            select Path.GetRelativePath(Root,file)+" -> "+target;
        Assert.Empty(broken);
    }
}
