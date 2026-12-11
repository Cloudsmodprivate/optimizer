using System.Text;

namespace CloudModz.Server.Tests;

/// <summary>Representaciones canónicas nuevas del protocolo HTTP, independientes del código del servidor.</summary>
internal static class TestJson
{
    public static StringContent Post(object? body) =>
        new(System.Text.Json.JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
}
