using System.Text;

using Nebula.Core.Learning;
using Nebula.Core.Perception;
using Nebula.Services.Perception;

namespace Nebula.Agent.Test.Perception;

public sealed class NebulaPerceptionServiceTest
{
    [Fact]
    public async Task document_is_read_locally_and_returns_text()
    {
        var root = CreateRoot();
        try
        {
            var path = Path.Combine(root, "notes.md");
            await File.WriteAllTextAsync(path, "O componente fica em Components/Chat.razor.");
            var service = new NebulaPerceptionService(new NebulaPerceptionOptions());

            var result = await service.AnalyzeAsync(new NebulaPerceptionRequest(path, WorkspaceRoot: root));

            Assert.True(result.Success);
            Assert.Equal(NebulaPerceptionKind.Document, result.Kind);
            Assert.Contains("Chat.razor", result.ExtractedText);
            Assert.Equal("local-document", result.Provider);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task file_outside_workspace_and_temp_is_rejected()
    {
        var root = CreateRoot();
        var outside = CreateRoot();
        try
        {
            var path = Path.Combine(outside, "secret.txt");
            await File.WriteAllTextAsync(path, "secret");
            var service = new NebulaPerceptionService(new NebulaPerceptionOptions());

            var result = await service.AnalyzeAsync(new NebulaPerceptionRequest(path, WorkspaceRoot: root));

            Assert.False(result.Success);
            Assert.Contains("fora do workspace", result.Error);
        }
        finally
        {
            DeleteRoot(root);
            DeleteRoot(outside);
        }
    }

    [Fact]
    public async Task image_without_ocr_reports_metadata_instead_of_hallucinating_vision()
    {
        var root = CreateRoot();
        try
        {
            var path = Path.Combine(root, "screenshot.png");
            await File.WriteAllBytesAsync(path, Convert.FromBase64String(TinyPng));
            var service = new NebulaPerceptionService(new NebulaPerceptionOptions
            {
                OcrCommand = "/definitely/missing/tesseract"
            });

            var result = await service.AnalyzeAsync(new NebulaPerceptionRequest(path, WorkspaceRoot: root));

            Assert.True(result.Success);
            Assert.Equal(NebulaPerceptionKind.Screenshot, result.Kind);
            Assert.Equal("metadata", result.Provider);
            Assert.Null(result.ExtractedText);
            Assert.Contains(result.Observations, value => value.Contains("Dimensoes: 1x1"));
            Assert.Contains(result.Observations, value => value.Contains("nao foi interpretada visualmente"));
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task local_ocr_command_extracts_image_text()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = CreateRoot();
        try
        {
            var path = Path.Combine(root, "screenshot.png");
            await File.WriteAllBytesAsync(path, Convert.FromBase64String(TinyPng));
            var command = Path.Combine(root, "ocr");
            await File.WriteAllTextAsync(
                command,
                """
                #!/bin/sh
                printf 'texto reconhecido pelo ocr'
                """);
            File.SetUnixFileMode(
                command,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var service = new NebulaPerceptionService(new NebulaPerceptionOptions
            {
                OcrCommand = command,
                OcrLanguage = "por"
            });

            var result = await service.AnalyzeAsync(new NebulaPerceptionRequest(path, WorkspaceRoot: root));

            Assert.True(result.Success);
            Assert.Equal("local-ocr", result.Provider);
            Assert.Equal("texto reconhecido pelo ocr", result.ExtractedText);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Fact]
    public async Task related_files_are_found_with_the_local_project_search()
    {
        var root = CreateRoot();
        try
        {
            var path = Path.Combine(root, "notes.md");
            await File.WriteAllTextAsync(path, "Chat component with mission panel.");
            var search = new FakeSearchService(
                new ProjectFileSearchHit(
                    Path.Combine(root, "Components", "Chat.razor"),
                    0.8,
                    "mission panel"));
            var service = new NebulaPerceptionService(
                new NebulaPerceptionOptions(),
                knowledgeSearch: search);

            var result = await service.AnalyzeAsync(new NebulaPerceptionRequest(
                path,
                "where is the mission panel?",
                root));

            Assert.True(result.Success);
            Assert.Single(result.RelatedFiles);
            Assert.Equal("where is the mission panel?", search.LastQuery);
            Assert.Contains("Chat.razor", result.RelatedFiles[0].Path);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    private const string TinyPng =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9Y9Z0ZkAAAAASUVORK5CYII=";

    private static string CreateRoot()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "nebula-perception-test",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void DeleteRoot(string root)
    {
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (Exception)
        {
        }
    }

    private sealed class FakeSearchService(ProjectFileSearchHit hit)
        : IKnowledgeSearchService
    {
        public string? LastQuery { get; private set; }

        public Task<IReadOnlyList<KnowledgeSearchHit>> SearchKnowledgeAsync(
            string query,
            int maxResults = 5,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<KnowledgeSearchHit>>([]);
        }

        public Task<IReadOnlyList<ProjectFileSearchHit>> SearchProjectAsync(
            string workspaceRoot,
            string query,
            int maxResults = 5,
            CancellationToken cancellationToken = default)
        {
            LastQuery = query;
            return Task.FromResult<IReadOnlyList<ProjectFileSearchHit>>([hit]);
        }
    }
}
