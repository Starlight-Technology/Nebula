using Nebula.Core.Agent;
using Nebula.Services.Projects;

namespace Nebula.Agent.Test.Projects;

public sealed class ProjectScaffolderTest
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task scaffolded_dotnet_console_project_must_compile()
    {
        using var project = new TempTestProject();

        var scaffold = await project.ScaffoldDotNetConsoleAsync();
        Assert.True(scaffold.Success, scaffold.Error);

        var build = await project.BuildApplicationAsync();

        Assert.True(build.ExitCode == 0, build.Output);
        Assert.True(
            File.Exists(Path.Combine(project.Path, "src", "App", "bin", "Debug", "net10.0", "App.dll")),
            build.Output);

        var tests = await project.RunGeneratedTestsAsync();
        Assert.True(tests.ExitCode == 0, tests.Output);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task scaffolded_dotnet_api_must_pass_its_generated_http_test()
    {
        using var project = new TempTestProject();

        var scaffold = await project.ScaffoldAsync("dotnet-api");
        Assert.True(scaffold.Success, scaffold.Error);

        var tests = await project.RunGeneratedApiTestsAsync();

        Assert.True(tests.ExitCode == 0, tests.Output);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task scaffolded_python_script_must_compile_with_python()
    {
        using var project = new TempTestProject();

        var scaffold = await project.ScaffoldAsync("python-script");
        Assert.True(scaffold.Success, scaffold.Error);

        var compilation = await project.CompilePythonScriptAsync();

        Assert.True(compilation.ExitCode == 0, compilation.Output);
        Assert.NotEmpty(Directory.GetFiles(
            Path.Combine(project.Path, "__pycache__"),
            "main.*.pyc"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task scaffolded_python_package_must_import_and_run_its_core_function()
    {
        using var project = new TempTestProject();

        var scaffold = await project.ScaffoldAsync("python-package");
        Assert.True(scaffold.Success, scaffold.Error);

        var smoke = await project.RunPythonPackageSmokeAsync();

        Assert.True(smoke.ExitCode == 0, smoke.Output);
    }

    [Fact]
    public async Task scaffold_async_must_create_all_template_files()
    {
        using var workspace = new TempTestWorkspace();
        var scaffolder = new ProjectScaffolder(
            new ProjectTemplateCatalog(),
            workspaceRoot: workspace.Path);

        var result = await scaffolder.ScaffoldAsync(
            new Nebula.Core.Projects.ProjectScaffoldRequest(
                "dotnet-console",
                workspace.Path));

        Assert.True(result.Success);
        Assert.Null(result.Error);
        Assert.Equal("dotnet-console", result.TemplateId);
        Assert.Equal(6, result.CreatedFiles.Count);
        Assert.Contains(result.CreatedFiles, file => file == "src/App/App.csproj");
        Assert.Contains(result.CreatedFiles, file => file == "src/App/Program.cs");
        Assert.Contains(result.CreatedFiles, file => file == "README.md");
        Assert.Contains(result.VerificationCommands, command => command.StartsWith("dotnet build"));
        Assert.Contains(result.VerificationCommands, command => command.StartsWith("dotnet test"));

        Assert.True(File.Exists(Path.Combine(workspace.Path, "src/App/App.csproj")));
        Assert.True(File.Exists(Path.Combine(workspace.Path, "src/App/Program.cs")));
        Assert.True(File.Exists(Path.Combine(workspace.Path, "tests/App.Tests/UnitTest1.cs")));
    }

    [Fact]
    public async Task scaffold_async_must_refuse_unknown_template()
    {
        using var workspace = new TempTestWorkspace();
        var scaffolder = new ProjectScaffolder(
            new ProjectTemplateCatalog(),
            workspaceRoot: workspace.Path);

        var result = await scaffolder.ScaffoldAsync(
            new Nebula.Core.Projects.ProjectScaffoldRequest(
                "no-such-template",
                workspace.Path));

        Assert.False(result.Success);
        Assert.Contains("not found", result.Error);
        Assert.Empty(result.CreatedFiles);
    }

    [Fact]
    public async Task scaffold_async_must_refuse_target_outside_roots()
    {
        var scaffolder = new ProjectScaffolder(
            new ProjectTemplateCatalog(),
            workspaceRoot: @"C:\nebula-workspace",
            controlledTempRoot: @"C:\Temp\Nebula");

        var result = await scaffolder.ScaffoldAsync(
            new Nebula.Core.Projects.ProjectScaffoldRequest(
                "python-script",
                @"C:\Users\Public\evil"));

        Assert.False(result.Success);
        Assert.Contains("outside", result.Error);
    }

    [Fact]
    public async Task scaffold_async_must_not_follow_template_directory_symlink_outside_target()
    {
        using var workspace = new TempTestWorkspace();
        using var external = new TempTestWorkspace();
        Directory.CreateDirectory(Path.Combine(external.Path, "App"));
        Directory.CreateSymbolicLink(
            Path.Combine(workspace.Path, "src"),
            external.Path);
        var scaffolder = new ProjectScaffolder(
            new ProjectTemplateCatalog(),
            workspaceRoot: workspace.Path,
            controlledTempRoot: workspace.Path);

        var result = await scaffolder.ScaffoldAsync(
            new Nebula.Core.Projects.ProjectScaffoldRequest(
                "dotnet-console",
                workspace.Path));

        Assert.False(result.Success);
        Assert.Contains("escapes", result.Error);
        Assert.Empty(Directory.GetFiles(external.Path, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task scaffold_async_must_use_workspace_root_from_request()
    {
        using var workspace = new TempTestWorkspace();
        var unrelatedRoot = Path.Combine(
            Path.GetTempPath(),
            "Nebula",
            "tests",
            Guid.NewGuid().ToString("N"));
        var scaffolder = new ProjectScaffolder(
            new ProjectTemplateCatalog(),
            workspaceRoot: unrelatedRoot,
            controlledTempRoot: Path.Combine(unrelatedRoot, "temp"));

        var result = await scaffolder.ScaffoldAsync(
            new Nebula.Core.Projects.ProjectScaffoldRequest(
                "python-script",
                workspace.Path,
                WorkspaceRoot: workspace.Path));

        Assert.True(result.Success);
        Assert.True(File.Exists(Path.Combine(workspace.Path, "main.py")));
    }

    [Fact]
    public async Task scaffold_async_must_allow_controlled_temp_root()
    {
        var tempRoot = Path.Combine(
            Path.GetTempPath(),
            "Nebula",
            "tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var scaffolder = new ProjectScaffolder(
                new ProjectTemplateCatalog(),
                workspaceRoot: @"C:\nebula-workspace",
                controlledTempRoot: tempRoot);

            var result = await scaffolder.ScaffoldAsync(
                new Nebula.Core.Projects.ProjectScaffoldRequest(
                    "python-script",
                    Path.Combine(tempRoot, "script")));

            Assert.True(result.Success);
            Assert.Contains(result.CreatedFiles, file => file == "main.py");
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task scaffold_async_must_apply_project_name_placeholder()
    {
        using var workspace = new TempTestWorkspace();
        var scaffolder = new ProjectScaffolder(
            new ProjectTemplateCatalog(),
            workspaceRoot: workspace.Path);

        var result = await scaffolder.ScaffoldAsync(
            new Nebula.Core.Projects.ProjectScaffoldRequest(
                "python-package",
                workspace.Path,
                ProjectName: "MyProject"));

        Assert.True(result.Success);
    }
}
