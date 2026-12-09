using System.Text.Json;

namespace BackendApi.Data;

public interface IRecordRepository
{
    Task<IReadOnlyList<RecordItem>> ListAsync(string? category, string? search, CancellationToken ct = default);
    Task<RecordItem?> GetAsync(string id, CancellationToken ct = default);
}

/// <summary>
/// Sample implementation: reads records from SampleData/records.json.
/// Swap for <c>EfRecordRepository</c> (see EfRecordRepository.cs) to read from a real database.
/// </summary>
public sealed class JsonRecordRepository : IRecordRepository
{
    private readonly IReadOnlyList<RecordItem> _records;

    public JsonRecordRepository(IWebHostEnvironment env)
    {
        _records = JsonFile.Load<List<RecordItem>>(env, "records.json");
    }

    public Task<IReadOnlyList<RecordItem>> ListAsync(string? category, string? search, CancellationToken ct = default)
    {
        IEnumerable<RecordItem> q = _records;
        if (!string.IsNullOrWhiteSpace(category))
            q = q.Where(r => r.Category.Equals(category, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(r => r.Name.Contains(search, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult<IReadOnlyList<RecordItem>>(q.ToList());
    }

    public Task<RecordItem?> GetAsync(string id, CancellationToken ct = default) =>
        Task.FromResult(_records.FirstOrDefault(r => r.Id.Equals(id, StringComparison.OrdinalIgnoreCase)));
}

public static class JsonFile
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static T Load<T>(IWebHostEnvironment env, string fileName)
    {
        var path = Path.Combine(env.ContentRootPath, "SampleData", fileName);
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options)
               ?? throw new InvalidOperationException($"Could not read {path}");
    }
}
