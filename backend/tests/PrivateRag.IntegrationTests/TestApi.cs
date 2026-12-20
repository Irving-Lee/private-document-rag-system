namespace PrivateRag.IntegrationTests;

using System.Net.Http.Json;
using System.Text.Json;

/// <summary>Shared HTTP helpers for the in-process API hosted by <see cref="ApiFixture"/>.</summary>
internal static class TestApi
{
    public static readonly TimeSpan IngestionTimeout = TimeSpan.FromSeconds(60);

    public static async Task<HttpResponseMessage> UploadAsync(
        HttpClient client,
        string fileName,
        string text,
        params (string Name, string Value)[] fields) =>
        await UploadAsync(client, fileName, System.Text.Encoding.UTF8.GetBytes(text), fields);

    public static async Task<HttpResponseMessage> UploadAsync(
        HttpClient client,
        string fileName,
        byte[] content,
        params (string Name, string Value)[] fields)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);

        foreach (var (name, value) in fields)
        {
            form.Add(new StringContent(value), name);
        }

        return await client.PostAsync("/api/documents", form);
    }

    public static async Task<Guid> UploadAndWaitReadyAsync(HttpClient client, string fileName, string text)
    {
        var response = await UploadAsync(client, fileName, text);
        response.EnsureSuccessStatusCode();
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await WaitForStatusAsync(client, id, "Ready");
        return id;
    }

    public static async Task<JsonElement> WaitForStatusAsync(HttpClient client, Guid id, string expected)
    {
        var deadline = DateTime.UtcNow + IngestionTimeout;

        while (DateTime.UtcNow < deadline)
        {
            var document = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}");
            var status = document.GetProperty("status").GetString();

            if (status == expected)
            {
                return document;
            }

            if (status is "Failed" or "Quarantined" && expected != status)
            {
                Assert.Fail($"Document {id} ended as {status} while waiting for {expected}.");
            }

            await Task.Delay(200);
        }

        Assert.Fail($"Document {id} did not reach {expected} within {IngestionTimeout}.");
        return default;
    }
}
