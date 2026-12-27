using System.Net;

namespace cxshell.Tests;

/// <summary>Answers the requests of the installers from memory, so the tests need no network.</summary>
internal sealed class FakeGitHub : HttpMessageHandler
{
    public Dictionary<string, byte[]> Files { get; } = new();

    public FakeGitHub Release(string repo, string tag, params (string Name, byte[] Content)[] assets)
    {
        var list = string.Join(",", assets.Select(a =>
            $$"""{"name":"{{a.Name}}","browser_download_url":"https://github.com/{{repo}}/releases/download/{{tag}}/{{a.Name}}"}"""));
        Files[$"https://api.github.com/repos/{repo}/releases/latest"] =
            System.Text.Encoding.UTF8.GetBytes($$"""{"tag_name":"{{tag}}","assets":[{{list}}]}""");
        foreach (var (name, content) in assets)
            Files[$"https://github.com/{repo}/releases/download/{tag}/{name}"] = content;
        return this;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        Task.FromResult(Files.TryGetValue(request.RequestUri!.ToString(), out var content)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) }
            : new HttpResponseMessage(HttpStatusCode.NotFound));
}

/// <summary>A machine without a network, or GitHub refusing more requests.</summary>
internal sealed class NoNetwork(HttpStatusCode? answer = null) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        answer is { } status
            ? Task.FromResult(new HttpResponseMessage(status))
            : throw new HttpRequestException("No such host is known");
}
