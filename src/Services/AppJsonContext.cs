using System.Text.Json;
using System.Text.Json.Serialization;
using pdf_fluent.Models;

namespace pdf_fluent.Services;

// Keep persisted property names unchanged; the update manifest uses web defaults.
// Metadata mode preserves null byte[] thumbnails; the fast-path writer turns
// them into empty base64 strings, breaking the favorites' thumbnail fallback.
[JsonSourceGenerationOptions(WriteIndented = true, GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(List<RecentDocument>))]
[JsonSerializable(typeof(PdfReadingPosition))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(HighlightPaletteSettings.PaletteData))]
internal partial class AppJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(R2UpdateCheckService.UpdateManifest))]
internal partial class UpdateJsonContext : JsonSerializerContext;
