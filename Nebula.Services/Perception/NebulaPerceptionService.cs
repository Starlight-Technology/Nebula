using System.Diagnostics;
using System.Text;

using Nebula.Core.Learning;
using Nebula.Core.Perception;
using Nebula.Core.Safety;
using Nebula.Services.Learning;

namespace Nebula.Services.Perception;

public sealed class NebulaPerceptionService : INebulaPerceptionService
{
    private static readonly HashSet<string> ImageExtensions = new(
        StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff"
    };

    private static readonly HashSet<string> DocumentExtensions = new(
        StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".txt", ".md", ".json", ".csv", ".log", ".xml", ".html",
        ".htm", ".doc", ".docx", ".rtf", ".odt"
    };

    private readonly NebulaPerceptionOptions options;
    private readonly ILearningSourceReader sourceReader;
    private readonly IKnowledgeSearchService? knowledgeSearch;

    public NebulaPerceptionService(
        NebulaPerceptionOptions options,
        ILearningSourceReader? sourceReader = null,
        IKnowledgeSearchService? knowledgeSearch = null)
    {
        this.options = options.Normalize();
        this.sourceReader = sourceReader ?? new LearningSourceReader();
        this.knowledgeSearch = knowledgeSearch;
    }

    public async Task<NebulaPerceptionResult> AnalyzeAsync(
        NebulaPerceptionRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!options.Enabled)
        {
            return Failure(string.Empty, 0, NebulaPerceptionKind.Unknown, "disabled", "percepcao desativada");
        }

        if (string.IsNullOrWhiteSpace(request.Path))
        {
            return Failure(string.Empty, 0, NebulaPerceptionKind.Unknown, "local", "caminho vazio");
        }

        string fullPath;
        try
        {
            fullPath = PathContainment.GetRealPath(request.Path.Trim());
        }
        catch (Exception ex)
        {
            return Failure(request.Path, 0, NebulaPerceptionKind.Unknown, "local", ex.Message);
        }

        if (fullPath.Any(char.IsControl))
        {
            return Failure(fullPath, 0, NebulaPerceptionKind.Unknown, "local", "caminho invalido");
        }

        if (!IsAllowed(fullPath, request.WorkspaceRoot))
        {
            return Failure(
                fullPath,
                0,
                NebulaPerceptionKind.Unknown,
                "local",
                "arquivo fora do workspace ou da area temporaria autorizada");
        }

        if (!File.Exists(fullPath))
        {
            return Failure(fullPath, 0, NebulaPerceptionKind.Unknown, "local", "arquivo nao encontrado");
        }

        var info = new FileInfo(fullPath);
        if (info.Length > options.MaxFileBytes)
        {
            return Failure(
                fullPath,
                info.Length,
                NebulaPerceptionKind.Unknown,
                "local",
                "arquivo excede o limite configurado");
        }

        var kind = DetectKind(fullPath);
        NebulaPerceptionResult result;
        if (kind is NebulaPerceptionKind.Image or NebulaPerceptionKind.Screenshot)
        {
            result = await AnalyzeImageAsync(fullPath, info.Length, kind, cancellationToken);
        }
        else
        {
            result = await AnalyzeDocumentAsync(fullPath, info.Length, cancellationToken);
        }

        var related = await FindRelatedFilesAsync(
            request,
            result.ExtractedText,
            cancellationToken);
        return result with { RelatedFiles = related };
    }

    private async Task<NebulaPerceptionResult> AnalyzeDocumentAsync(
        string path,
        long size,
        CancellationToken cancellationToken)
    {
        var observations = new List<string>
        {
            $"Tipo: {Path.GetExtension(path).TrimStart('.').ToUpperInvariant()}",
            $"Tamanho: {FormatBytes(size)}"
        };
        var documents = await sourceReader.ReadFilesAsync([path], cancellationToken);
        var content = documents.FirstOrDefault()?.Content;
        if (string.IsNullOrWhiteSpace(content))
        {
            return new NebulaPerceptionResult(
                false,
                path,
                size,
                NebulaPerceptionKind.Document,
                "local-document",
                "Formato de documento nao suportado para extracao local.",
                null,
                observations,
                [],
                "nao foi possivel extrair texto do documento");
        }

        var text = Truncate(content);
        observations.Add($"Texto extraido: {text.Length} caractere(s).");
        if (Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            observations.Add("PDF tratado como texto; paginas e imagens nao sao interpretadas visualmente.");
        }

        return new NebulaPerceptionResult(
            true,
            path,
            size,
            NebulaPerceptionKind.Document,
            "local-document",
            $"Documento {Path.GetFileName(path)} lido localmente ({text.Length} caracteres).",
            text,
            observations,
            []);
    }

    private async Task<NebulaPerceptionResult> AnalyzeImageAsync(
        string path,
        long size,
        NebulaPerceptionKind kind,
        CancellationToken cancellationToken)
    {
        var observations = new List<string>
        {
            $"Tipo: {Path.GetExtension(path).TrimStart('.').ToUpperInvariant()}",
            $"Tamanho: {FormatBytes(size)}"
        };
        var dimensions = TryReadImageDimensions(path);
        if (dimensions is not null)
        {
            observations.Add($"Dimensoes: {dimensions}");
        }

        var ocr = await TryRunOcrAsync(path, cancellationToken);
        if (ocr.Success && !string.IsNullOrWhiteSpace(ocr.Text))
        {
            var text = Truncate(ocr.Text);
            observations.Add($"OCR local: {text.Length} caractere(s) reconhecido(s).");
            return new NebulaPerceptionResult(
                true,
                path,
                size,
                kind,
                "local-ocr",
                $"{KindLabel(kind)} {Path.GetFileName(path)} processada com OCR local ({text.Length} caracteres).",
                text,
                observations,
                []);
        }

        observations.Add(ocr.Error ?? "OCR nao configurado.");
        observations.Add("A imagem nao foi interpretada visualmente; apenas metadados foram lidos.");
        return new NebulaPerceptionResult(
            true,
            path,
            size,
            kind,
            "metadata",
            $"{KindLabel(kind)} {Path.GetFileName(path)} reconhecida por metadados; leitura visual indisponivel.",
            null,
            observations,
            []);
    }

    private async Task<IReadOnlyList<NebulaPerceptionRelatedFile>> FindRelatedFilesAsync(
        NebulaPerceptionRequest request,
        string? extractedText,
        CancellationToken cancellationToken)
    {
        if (knowledgeSearch is null ||
            options.MaxRelatedFiles == 0 ||
            string.IsNullOrWhiteSpace(request.WorkspaceRoot))
        {
            return [];
        }

        var query = string.IsNullOrWhiteSpace(request.Question)
            ? extractedText
            : request.Question;
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        if (query.Length > 600)
        {
            query = query[..600];
        }

        try
        {
            var hits = await knowledgeSearch.SearchProjectAsync(
                request.WorkspaceRoot,
                query,
                options.MaxRelatedFiles,
                cancellationToken);
            return hits.Select(hit => new NebulaPerceptionRelatedFile(
                    hit.Path,
                    hit.Score,
                    Truncate(hit.Snippet, 240)))
                .ToList();
        }
        catch (Exception)
        {
            return [];
        }
    }

    private async Task<(bool Success, string? Text, string? Error)> TryRunOcrAsync(
        string path,
        CancellationToken cancellationToken)
    {
        if (!IsCommandAvailable(options.OcrCommand))
        {
            return (false, null, $"OCR indisponivel: '{options.OcrCommand}' nao encontrado.");
        }

        var startInfo = new ProcessStartInfo(options.OcrCommand)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(path);
        startInfo.ArgumentList.Add("stdout");
        if (!string.IsNullOrWhiteSpace(options.OcrLanguage))
        {
            startInfo.ArgumentList.Add("-l");
            startInfo.ArgumentList.Add(options.OcrLanguage);
        }

        using var timeout = new CancellationTokenSource(
            TimeSpan.FromSeconds(options.TimeoutSeconds));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeout.Token);
        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                return (false, null, "nao foi possivel iniciar o OCR");
            }
        }
        catch (Exception ex)
        {
            return (false, null, ex.Message);
        }

        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(linked.Token);
            var stderr = process.StandardError.ReadToEndAsync(linked.Token);
            await process.WaitForExitAsync(linked.Token);
            var output = await stdout;
            var error = await stderr;
            if (process.ExitCode != 0)
            {
                return (false, null, string.IsNullOrWhiteSpace(error)
                    ? $"OCR terminou com codigo {process.ExitCode}"
                    : error.Trim());
            }

            return string.IsNullOrWhiteSpace(output)
                ? (false, null, "OCR nao reconheceu texto")
                : (true, output.Trim(), null);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            return (false, null, "OCR cancelado ou expirado");
        }
        catch (Exception ex)
        {
            TryKill(process);
            return (false, null, ex.Message);
        }
    }

    private static bool IsAllowed(string path, string? workspaceRoot)
    {
        if (!string.IsNullOrWhiteSpace(workspaceRoot) &&
            PathContainment.IsUnder(path, workspaceRoot))
        {
            return true;
        }

        var temp = Path.GetTempPath();
        return PathContainment.IsUnder(path, Path.Combine(temp, "nebula-perception")) ||
               PathContainment.IsUnder(path, Path.Combine(temp, "nebula-workspace"));
    }

    private static NebulaPerceptionKind DetectKind(string path)
    {
        var extension = Path.GetExtension(path);
        if (ImageExtensions.Contains(extension))
        {
            var normalized = path.Replace('\\', '/');
            var name = Path.GetFileNameWithoutExtension(path);
            return name.Contains("screenshot", StringComparison.OrdinalIgnoreCase) ||
                   normalized.Contains("/screenshots/", StringComparison.OrdinalIgnoreCase) ||
                   normalized.Contains("/.nebula/", StringComparison.OrdinalIgnoreCase)
                ? NebulaPerceptionKind.Screenshot
                : NebulaPerceptionKind.Image;
        }

        return DocumentExtensions.Contains(extension)
            ? NebulaPerceptionKind.Document
            : NebulaPerceptionKind.Unknown;
    }

    private string Truncate(string text)
    {
        return Truncate(text, options.MaxExtractedCharacters);
    }

    private static string Truncate(string text, int max)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= max ? trimmed : trimmed[..max];
    }

    private static string KindLabel(NebulaPerceptionKind kind)
    {
        return kind switch
        {
            NebulaPerceptionKind.Screenshot => "Captura de tela",
            NebulaPerceptionKind.Image => "Imagem",
            NebulaPerceptionKind.Document => "Documento",
            _ => "Arquivo"
        };
    }

    private static string? TryReadImageDimensions(string path)
    {
        try
        {
            var buffer = new byte[256 * 1024];
            int read;
            using (var stream = File.OpenRead(path))
            {
                read = stream.Read(buffer, 0, buffer.Length);
            }

            if (read >= 24 &&
                buffer[0] == 0x89 && buffer[1] == 0x50 && buffer[2] == 0x4E && buffer[3] == 0x47)
            {
                var width = ReadBigEndianInt32(buffer, 16);
                var height = ReadBigEndianInt32(buffer, 20);
                return $"{width}x{height}";
            }

            if (read >= 10 &&
                buffer[0] == 'G' && buffer[1] == 'I' && buffer[2] == 'F')
            {
                var width = buffer[6] | (buffer[7] << 8);
                var height = buffer[8] | (buffer[9] << 8);
                return $"{width}x{height}";
            }

            if (read >= 26 && buffer[0] == 'B' && buffer[1] == 'M')
            {
                var width = BitConverter.ToInt32(buffer, 18);
                var height = Math.Abs(BitConverter.ToInt32(buffer, 22));
                return $"{width}x{height}";
            }

            if (read >= 4 && buffer[0] == 0xFF && buffer[1] == 0xD8)
            {
                var index = 2;
                while (index + 9 < read)
                {
                    if (buffer[index] != 0xFF)
                    {
                        index++;
                        continue;
                    }

                    var marker = buffer[index + 1];
                    if (marker is 0xC0 or 0xC1 or 0xC2 or 0xC3)
                    {
                        var height = (buffer[index + 5] << 8) | buffer[index + 6];
                        var width = (buffer[index + 7] << 8) | buffer[index + 8];
                        return $"{width}x{height}";
                    }

                    if (marker is 0xD8 or 0xD9 || marker is >= 0xD0 and <= 0xD7)
                    {
                        index += 2;
                        continue;
                    }

                    if (index + 4 > read)
                    {
                        break;
                    }

                    var length = (buffer[index + 2] << 8) | buffer[index + 3];
                    if (length < 2)
                    {
                        break;
                    }

                    index += 2 + length;
                }
            }
        }
        catch (Exception)
        {
        }

        return null;
    }

    private static int ReadBigEndianInt32(byte[] buffer, int offset)
    {
        return (buffer[offset] << 24) |
               (buffer[offset + 1] << 16) |
               (buffer[offset + 2] << 8) |
               buffer[offset + 3];
    }

    private static bool IsCommandAvailable(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return false;
        }

        if (Path.IsPathRooted(command))
        {
            return File.Exists(command);
        }

        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var candidates = OperatingSystem.IsWindows()
            ? new[] { command, command + ".exe", command + ".cmd", command + ".bat" }
            : new[] { command };
        foreach (var directory in path.Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                continue;
            }

            foreach (var candidate in candidates)
            {
                try
                {
                    if (File.Exists(Path.Combine(directory, candidate)))
                    {
                        return true;
                    }
                }
                catch (Exception)
                {
                }
            }
        }

        return false;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception)
        {
        }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        if (bytes < 1024 * 1024)
        {
            return $"{bytes / 1024.0:F1} KB";
        }

        return $"{bytes / (1024.0 * 1024.0):F1} MB";
    }

    private static NebulaPerceptionResult Failure(
        string path,
        long size,
        NebulaPerceptionKind kind,
        string provider,
        string error)
    {
        return new NebulaPerceptionResult(
            false,
            path,
            size,
            kind,
            provider,
            error,
            null,
            [],
            [],
            error);
    }
}
