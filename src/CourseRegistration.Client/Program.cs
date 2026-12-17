using System.Net.Http.Json;
using System.Text.Json;

var apiBaseUrl = args.Length > 0
    ? args[0].TrimEnd('/')
    : "http://localhost:5000";

using var http = new HttpClient
{
    BaseAddress = new Uri(apiBaseUrl)
};

var compactQuery = """
query {
  courses {
    id
    code
    name
  }
}
""";

var fullQuery = """
query {
  courses {
    id
    code
    name
    maxCapacity
    enrolledCount
  }
}
""";

var invalidQuery = """
query {
  courses {
    id
    price
  }
}
""";

await SendQueryAsync(http, "1. Truy van rut gon (id, code, name)", compactQuery);
await SendQueryAsync(http, "2. Truy van day du tat ca cac truong", fullQuery);
await SendQueryAsync(http, "3. Truy van loi (yeu cau truong price khong ho tro)", invalidQuery);

static async Task SendQueryAsync(HttpClient http, string title, string query)
{
    Console.WriteLine();
    Console.WriteLine(title);
    Console.WriteLine(new string('-', title.Length));
    Console.WriteLine(query);

    try
    {
        var response = await http.PostAsJsonAsync("/graphql", new GraphqlRequest(query));
        var body = await response.Content.ReadFromJsonAsync<GraphqlResponse>();

        if (!response.IsSuccessStatusCode)
        {
            Console.WriteLine($"Loi {(int)response.StatusCode}: {string.Join(", ", body?.Errors ?? [])}");
            return;
        }

        var json = JsonSerializer.Serialize(
            body?.Data,
            new JsonSerializerOptions { WriteIndented = true });

        Console.WriteLine(json);
    }
    catch (HttpRequestException ex)
    {
        Console.WriteLine($"Loi ket noi HTTP: {ex.Message}");
    }
    catch (JsonException ex)
    {
        Console.WriteLine($"Loi doc JSON: {ex.Message}");
    }
}

record GraphqlRequest(string Query);
record GraphqlResponse(JsonElement? Data, string[]? Errors);