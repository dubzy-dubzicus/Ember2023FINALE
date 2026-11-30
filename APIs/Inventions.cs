using System.Text.Json;

namespace asdfasdf.APIs;

// Galium invention persistence.
//
// The 2023 client uploads the room/invention blob through POST /upload (which
// writes to wwwroot/room), then calls /api/inventions/v6/save with the returned
// filename. Gallium had no save route at all, so the client fell through to the
// catch-all and the save failed. This store keeps the metadata next to the
// other ServerData state, using JSON files so nothing external is required.
public static class Inventions
{
    private const string BasePath = "api/inventions";
    private const long FirstInventionId = 5012352472715840656;
    private const int PublishPermission = 100;

    private static readonly object StoreLock = new();
    private static readonly string StoreDirectory = "ServerData/Inventions";
    private static readonly string StoreFile = Path.Combine(StoreDirectory, "inventions.json");
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static void Init(WebApplication app)
    {
        Directory.CreateDirectory(StoreDirectory);

        if (!File.Exists(StoreFile))
        {
            Persist(new InventionStore());
        }

        // Primary Maker Pen save path.
        app.MapMethods("/api/inventions/v6/save", new[] { "POST", "PUT" }, HandleSave).DisableAntiforgery();
        app.MapMethods("/api/inventions/v1/save", new[] { "POST", "PUT" }, HandleSave).DisableAntiforgery();
        app.MapMethods("/api/recreations/v1/save", new[] { "POST", "PUT" }, HandleSave).DisableAntiforgery();

        app.MapMethods("/api/inventions/v4/addversion", new[] { "PATCH", "POST", "PUT" }, HandleAddVersion).DisableAntiforgery();
        app.MapMethods("/api/inventions/v3/publish", new[] { "POST", "PUT" }, HandlePublish).DisableAntiforgery();
        app.MapMethods("/api/inventions/v1/unpublish", new[] { "POST", "PUT" }, HandleUnpublish).DisableAntiforgery();
        app.MapMethods("/api/inventions/v1/update", new[] { "GET", "POST", "PUT", "PATCH" }, HandleUpdate).DisableAntiforgery();
        app.MapMethods("/api/inventions/v1/updateprice", new[] { "POST", "PUT" }, HandleUpdatePrice).DisableAntiforgery();
        app.MapMethods("/api/inventions/v1/settags", new[] { "POST", "PUT" }, HandleSetTags).DisableAntiforgery();
        app.MapMethods("/api/inventions/v1/cheer", new[] { "POST", "PUT" }, HandleCheer).DisableAntiforgery();
        app.MapMethods("/api/inventions/v1/delete", new[] { "GET", "POST", "DELETE" }, HandleDelete).DisableAntiforgery();

        app.MapGet("/api/inventions/v2/mine", HandleMine);
        app.MapGet("/api/inventions/v2/search", HandleSearch);
        app.MapGet("/api/inventions/v1/featured", HandleFeatured);
        app.MapGet("/api/inventions/v1/fromcreators", HandleFeatured);
        app.MapGet("/api/inventions/v1/toptoday", HandleFeatured);
        app.MapGet("/api/inventions/v1/featureddormskins", HandleFeatured);
        app.MapGet("/api/inventions/v1/room", HandleRoom);
        app.MapGet("/api/inventions/v1/details", HandleDetails);
        app.MapMethods("/api/inventions/v2/batch", new[] { "GET", "POST" }, HandleBatch).DisableAntiforgery();
        app.MapGet("/api/inventions/v1/versions", HandleVersions);
        app.MapGet("/api/inventions/v1/version", HandleVersion);
        app.MapGet("/api/inventions/v1/fulllineageowner", HandleFullLineageOwner);

        // Read-only helpers the 2023 client probes while opening the maker UI.
        app.MapGet("/api/inventions/v1/tagfilters", () => Results.Json(new[]
        {
            "Dorm Skin", "Decoration", "Furniture", "Game", "Gadget",
            "Prop", "Costume", "Art", "Music", "Template"
        }));
        app.MapMethods("/api/inventions/v1/dormskinsfromids", new[] { "GET", "POST" }, HandleBatch).DisableAntiforgery();
        app.MapMethods("/api/inventions/v1/report", new[] { "POST", "PUT" }, (HttpRequest request) =>
        {
            return GetPlayerId(request) > 0
                ? Results.Json(new { success = true })
                : Results.Json(new { success = false }, statusCode: 401);
        }).DisableAntiforgery();

        // Recreations share the invention store but have a separate read path.
        app.MapGet("/api/recreations/v1/save", () => Results.Json(new Dictionary<string, object>()));
        app.MapGet("/api/inventions/v1/upload", () => Results.Json(new Dictionary<string, object>()));
        app.MapMethods("/api/inventions/v1/upload", new[] { "POST", "PUT" }, HandleSave).DisableAntiforgery();
    }

    private static long GetPlayerId(HttpRequest request)
    {
        string? header = request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(header))
        {
            return 0;
        }

        string normalized = NormalizeToken(header);
        foreach (LoggedInUser user in Auth.currentUsers ?? new())
        {
            if (!string.IsNullOrWhiteSpace(user.token) && NormalizeToken(user.token) == normalized && user.id > 0)
            {
                return user.id;
            }
        }

        return 0;
    }

    private static string NormalizeToken(string token)
        => token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? token[7..].Trim() : token.Trim();

    private static async Task<T?> ReadBodyAsync<T>(HttpRequest request) where T : class
    {
        string body = await new StreamReader(request.Body).ReadToEndAsync();
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(body, ReadOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task<JsonElement?> ReadElementAsync(HttpRequest request)
    {
        string body = await new StreamReader(request.Body).ReadToEndAsync();
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            return JsonDocument.Parse(body).RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string ReadString(JsonElement? element, string name, string fallback = "")
    {
        if (element == null || element.Value.ValueKind != JsonValueKind.Object)
        {
            return fallback;
        }

        foreach (JsonProperty property in element.Value.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase) &&
                property.Value.ValueKind == JsonValueKind.String)
            {
                return property.Value.GetString() ?? fallback;
            }
        }

        return fallback;
    }

    private static long ReadLong(JsonElement? element, string name, long fallback = 0)
    {
        if (element == null || element.Value.ValueKind != JsonValueKind.Object)
        {
            return fallback;
        }

        foreach (JsonProperty property in element.Value.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out long value))
                {
                    return value;
                }

                if (property.Value.ValueKind == JsonValueKind.String && long.TryParse(property.Value.GetString(), out long parsed))
                {
                    return parsed;
                }
            }
        }

        return fallback;
    }

    private static int ReadInt(JsonElement? element, string name, int fallback = 0)
        => (int)Math.Clamp(ReadLong(element, name, fallback), int.MinValue, int.MaxValue);

    private static bool ReadBool(JsonElement? element, string name, bool fallback = false)
    {
        if (element == null || element.Value.ValueKind != JsonValueKind.Object)
        {
            return fallback;
        }

        foreach (JsonProperty property in element.Value.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                if (property.Value.ValueKind == JsonValueKind.True)
                {
                    return true;
                }

                if (property.Value.ValueKind == JsonValueKind.False)
                {
                    return false;
                }
            }
        }

        return fallback;
    }

    private static long GetLongQuery(HttpRequest request, params string[] names)
    {
        foreach (string name in names)
        {
            if (request.Query.TryGetValue(name, out var value) && long.TryParse(value.ToString(), out long parsed))
            {
                return parsed;
            }
        }

        return 0;
    }

    private static InventionStore LoadStore()
    {
        lock (StoreLock)
        {
            if (!File.Exists(StoreFile))
            {
                return new InventionStore();
            }

            try
            {
                return JsonSerializer.Deserialize<InventionStore>(File.ReadAllText(StoreFile), ReadOptions) ?? new InventionStore();
            }
            catch (JsonException)
            {
                return new InventionStore();
            }
        }
    }

    private static void Persist(InventionStore store)
    {
        lock (StoreLock)
        {
            Directory.CreateDirectory(StoreDirectory);
            if (File.Exists(StoreFile))
            {
                File.Copy(StoreFile, StoreFile + ".bak", true);
            }

            string temp = StoreFile + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(store));
            File.Move(temp, StoreFile, true);
        }
    }

    private static InventionRecord? Find(InventionStore store, long inventionId)
        => store.Inventions.FirstOrDefault(i => i.InventionId == inventionId);

    private static List<long> ReadIdList(JsonElement? element, string name)
    {
        var result = new List<long>();
        if (element == null || element.Value.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        foreach (JsonProperty property in element.Value.EnumerateObject())
        {
            if (!string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase) ||
                property.Value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (JsonElement item in property.Value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out long value))
                {
                    result.Add(value);
                }
            }
        }

        return result;
    }

    private static async Task<IResult> HandleSave(HttpRequest request)
    {
        long playerId = GetPlayerId(request);
        if (playerId <= 0)
        {
            return Results.Json(new { MFCGPPKIGPL = 2 }, statusCode: 401);
        }

        JsonElement? body = await ReadElementAsync(request);
        string name = ReadString(body, "name");
        string description = ReadString(body, "description");
        string imageName = ReadString(body, "imageName");
        string blobName = ReadString(body, "inventionDataFilename");

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(blobName))
        {
            return Results.Json(new { MFCGPPKIGPL = 1 });
        }

        var store = LoadStore();
        long inventionId = store.NextInventionId;
        if (Find(store, inventionId) != null)
        {
            inventionId = store.Inventions.Max(i => i.InventionId) + 1;
        }

        store.NextInventionId = inventionId + 1;

        var now = DateTime.UtcNow;
        var invention = new InventionRecord
        {
            InventionId = inventionId,
            CreatorPlayerId = playerId,
            Name = name,
            Description = description,
            ImageName = imageName,
            InstantiationCost = ReadInt(body, "instantiationCost"),
            LightsCost = ReadInt(body, "lightsCost"),
            ChipsCost = ReadInt(body, "chipsCost"),
            CloudVariablesCost = ReadInt(body, "cloudVariablesCost"),
            AiCost = ReadInt(body, "aiCost"),
            CreationRoomId = ReadLong(body, "creationRoomId", -1),
            ReferencedInventions = ReadIdList(body, "referencedInventions"),
            CreatorAccountRole = ReadInt(body, "creatorAccountRole", PublishPermission),
            CreatedAt = now,
            ModifiedAt = now,
            ReplicationId = Guid.NewGuid().ToString("N")
        };

        var version = new InventionVersionRecord
        {
            InventionId = inventionId,
            VersionNumber = 1,
            BlobName = blobName,
            ReplicationId = Guid.NewGuid().ToString("N"),
            InstantiationCost = invention.InstantiationCost,
            LightsCost = invention.LightsCost,
            ChipsCost = invention.ChipsCost,
            CloudVariablesCost = invention.CloudVariablesCost,
            AiCost = invention.AiCost,
            CreationRoomId = invention.CreationRoomId,
            ReferencedInventions = new List<long>(invention.ReferencedInventions)
        };

        invention.Versions.Add(version);
        store.Inventions.Add(invention);
        Persist(store);

        Console.WriteLine($"(Inventions) saved {inventionId} for player {playerId} as {name}");

        return Results.Json(SaveResponse(invention, version));
    }

    private static object SaveResponse(InventionRecord invention, InventionVersionRecord version)
        => new Dictionary<string, object?>
        {
            ["MFCGPPKIGPL"] = 0,
            ["ALIAEDKFHHK"] = Summary(invention),
            ["PFKFBEIOCFD"] = VersionWire(invention, version)
        };

    // MJECFNEOIDO. The client's Utf8json deserialiser rejects unknown keys, so
    // these obfuscated names are the actual wire contract.
    private static Dictionary<string, object?> Summary(InventionRecord invention)
        => new()
        {
            ["LCPICDGKEHG"] = invention.InventionId,
            ["DNENADCLINF"] = invention.Name,
            ["NPCGPCCHPEH"] = invention.CheerCount,
            ["DBDKMHBCKAJ"] = invention.Description,
            ["AHNNNHNHPIN"] = invention.ImageName,
            ["HMEAENLFNFA"] = "RecRoomStudio",
            ["BDHGPKKPPFB"] = invention.Price,
            ["AKPOFCPIOMP"] = invention.IsAGInvention ? 1 : 0,
            ["NBMKBINLCEA"] = invention.CreatedAt,
            ["BCMJAHJKGFK"] = invention.ModifiedAt,
            ["IMBEFNCKOKE"] = null,
            ["BIAKFDECIKJ"] = null,
            ["CJOGFJAHBAH"] = invention.CurrentVersionNumber,
            ["JKGFIAAIKBO"] = invention.NumDownloads,
            ["CMPCHOEIMFB"] = invention.NumPlayersHaveUsedInRoom,
            ["CNAEHFOHMAH"] = invention.IsPublished ? 1 : 0,
            ["IHENKDEJLPO"] = invention.IsCertifiedInvention ? 1 : 0,
            ["FFGEGOAHOCG"] = invention.AllowTrial,
            ["LGCPGBKHAGJ"] = invention.HideFromPlayer,
            ["IHHMNNBPJPK"] = false,
            ["IGHAPAJGJEL"] = null,
            ["GDJOCHJNNPC"] = false
        };

    // JBOFDIJGPBG. The last two strings are the blob/replication pair used by
    // the client's DFPEINLMLJH cache key.
    private static Dictionary<string, object?> VersionWire(InventionRecord invention, InventionVersionRecord version)
        => new()
        {
            ["LCPICDGKEHG"] = version.InventionId,
            ["DNENADCLINF"] = invention.Name,
            ["AOEOACAGLIG"] = version.VersionNumber,
            ["LKECEMMKKAL"] = version.InstantiationCost,
            ["NAKBLPFOMEC"] = version.LightsCost,
            ["FKDKLIBKILC"] = version.ChipsCost,
            ["FBBPMMIMMAF"] = version.CloudVariablesCost,
            ["MNOPGIKMPGF"] = version.BlobName,
            ["MDFONEACENH"] = version.ReplicationId
        };

    private static object VersionData(InventionVersionRecord version)
        => new
        {
            version.BlobName,
            version.ChipsCost,
            version.CloudVariablesCost,
            version.InstantiationCost,
            version.InventionId,
            version.LightsCost,
            version.ReplicationId,
            version.VersionNumber
        };

    private static object InventionData(InventionRecord invention)
        => new
        {
            invention.AllowTrial,
            invention.CheerCount,
            CreatedAt = invention.CreatedAt.ToString("O"),
            CreatorPermission = PublishPermission,
            invention.CreatorPlayerId,
            invention.CurrentVersionNumber,
            invention.Description,
            GeneralPermission = PublishPermission,
            invention.HideFromPlayer,
            invention.ImageName,
            invention.InventionId,
            invention.IsAGInvention,
            invention.IsCertifiedInvention,
            invention.IsPublished,
            ModifiedAt = invention.ModifiedAt.ToString("O"),
            invention.Name,
            invention.NumDownloads,
            invention.NumPlayersHaveUsedInRoom,
            invention.Price,
            invention.ReplicationId
        };

    private static async Task<IResult> HandleAddVersion(HttpRequest request)
    {
        long playerId = GetPlayerId(request);
        if (playerId <= 0)
        {
            return Results.Json(new { MFCGPPKIGPL = 2 }, statusCode: 401);
        }

        JsonElement? body = await ReadElementAsync(request);
        long inventionId = ReadLong(body, "inventionId");
        string blobName = ReadString(body, "inventionDataFilename");

        var store = LoadStore();
        InventionRecord? invention = Find(store, inventionId);
        if (invention == null)
        {
            return Results.Json(new { MFCGPPKIGPL = 7 });
        }

        if (invention.CreatorPlayerId != playerId)
        {
            return Results.Json(new { MFCGPPKIGPL = 6 });
        }

        if (string.IsNullOrWhiteSpace(blobName))
        {
            return Results.Json(new { MFCGPPKIGPL = 1 });
        }

        var version = new InventionVersionRecord
        {
            InventionId = inventionId,
            VersionNumber = invention.Versions.Count == 0 ? 1 : invention.Versions.Max(v => v.VersionNumber) + 1,
            BlobName = blobName,
            ReplicationId = Guid.NewGuid().ToString("N"),
            InstantiationCost = ReadInt(body, "instantiationCost"),
            LightsCost = ReadInt(body, "lightsCost"),
            ChipsCost = ReadInt(body, "chipsCost"),
            CloudVariablesCost = ReadInt(body, "cloudVariablesCost"),
            AiCost = ReadInt(body, "aiCost"),
            CreationRoomId = ReadLong(body, "creationRoomId", invention.CreationRoomId),
            ReferencedInventions = ReadIdList(body, "referencedInventions")
        };

        invention.Versions.Add(version);
        invention.CurrentVersionNumber = version.VersionNumber;
        invention.ModifiedAt = DateTime.UtcNow;
        Persist(store);

        return Results.Json(SaveResponse(invention, version));
    }

    private static async Task<IResult> HandlePublish(HttpRequest request)
    {
        long playerId = GetPlayerId(request);
        if (playerId <= 0)
        {
            return Results.Json(new { MFCGPPKIGPL = 2 }, statusCode: 401);
        }

        JsonElement? body = await ReadElementAsync(request);
        long inventionId = ReadLong(body, "inventionId", GetLongQuery(request, "inventionId", "id"));
        var store = LoadStore();
        InventionRecord? invention = Find(store, inventionId);
        if (invention == null)
        {
            return Results.Json(new { MFCGPPKIGPL = 7 });
        }

        if (invention.CreatorPlayerId != playerId)
        {
            return Results.Json(new { MFCGPPKIGPL = 6 });
        }

        invention.IsPublished = true;
        invention.ModifiedAt = DateTime.UtcNow;
        Persist(store);

        return Results.Json(new Dictionary<string, object?>
        {
            ["MFCGPPKIGPL"] = 0,
            ["ALIAEDKFHHK"] = Summary(invention)
        });
    }

    private static async Task<IResult> HandleUnpublish(HttpRequest request)
    {
        long playerId = GetPlayerId(request);
        if (playerId <= 0)
        {
            return Results.Json(new { MFCGPPKIGPL = 2 }, statusCode: 401);
        }

        JsonElement? body = await ReadElementAsync(request);
        long inventionId = ReadLong(body, "inventionId", GetLongQuery(request, "inventionId", "id"));
        var store = LoadStore();
        InventionRecord? invention = Find(store, inventionId);
        if (invention == null)
        {
            return Results.Json(new { MFCGPPKIGPL = 7 });
        }

        if (invention.CreatorPlayerId != playerId)
        {
            return Results.Json(new { MFCGPPKIGPL = 6 });
        }

        invention.IsPublished = false;
        invention.ModifiedAt = DateTime.UtcNow;
        Persist(store);

        return Results.Json(new Dictionary<string, object?>
        {
            ["MFCGPPKIGPL"] = 0,
            ["ALIAEDKFHHK"] = Summary(invention)
        });
    }

    private static async Task<IResult> HandleUpdate(HttpRequest request)
    {
        long playerId = GetPlayerId(request);
        if (playerId <= 0)
        {
            return Results.Json(new { MFCGPPKIGPL = 2 }, statusCode: 401);
        }

        JsonElement? body = await ReadElementAsync(request);
        long inventionId = ReadLong(body, "inventionId", GetLongQuery(request, "inventionId", "id"));
        var store = LoadStore();
        InventionRecord? invention = Find(store, inventionId);
        if (invention == null)
        {
            return Results.Json(new { MFCGPPKIGPL = 7 });
        }

        if (invention.CreatorPlayerId != playerId)
        {
            return Results.Json(new { MFCGPPKIGPL = 6 });
        }

        string name = ReadString(body, "name", request.Query["name"].ToString());
        string description = ReadString(body, "description", request.Query["description"].ToString());
        string imageName = ReadString(body, "imageName", request.Query["imageName"].ToString());

        if (!string.IsNullOrWhiteSpace(name))
        {
            invention.Name = name;
        }

        if (!string.IsNullOrWhiteSpace(description))
        {
            invention.Description = description;
        }

        if (!string.IsNullOrWhiteSpace(imageName))
        {
            invention.ImageName = imageName;
        }

        if (ReadOptionalLong(request, body, "price", out long price))
        {
            invention.Price = (int)Math.Clamp(price, int.MinValue, int.MaxValue);
        }

        if (ReadOptionalBool(request, body, "isPublished", out bool isPublished))
        {
            invention.IsPublished = isPublished;
        }

        if (ReadOptionalBool(request, body, "allowTrial", out bool allowTrial))
        {
            invention.AllowTrial = allowTrial;
        }

        if (ReadOptionalBool(request, body, "hideFromPlayer", out bool hideFromPlayer))
        {
            invention.HideFromPlayer = hideFromPlayer;
        }

        invention.ModifiedAt = DateTime.UtcNow;
        Persist(store);

        return Results.Json(InventionData(invention));
    }

    private static bool ReadOptionalLong(HttpRequest request, JsonElement? body, string name, out long value)
    {
        if (body != null && body.Value.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in body.Value.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out value))
                    {
                        return true;
                    }

                    break;
                }
            }
        }

        if (request.Query.TryGetValue(name, out var query) && long.TryParse(query.ToString(), out value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    private static bool ReadOptionalBool(HttpRequest request, JsonElement? body, string name, out bool value)
    {
        if (body != null && body.Value.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in body.Value.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    if (property.Value.ValueKind == JsonValueKind.True || property.Value.ValueKind == JsonValueKind.False)
                    {
                        value = property.Value.GetBoolean();
                        return true;
                    }

                    if (property.Value.ValueKind == JsonValueKind.String && bool.TryParse(property.Value.GetString(), out value))
                    {
                        return true;
                    }

                    break;
                }
            }
        }

        if (request.Query.TryGetValue(name, out var query) && bool.TryParse(query.ToString(), out value))
        {
            return true;
        }

        value = false;
        return false;
    }

    private static async Task<IResult> HandleUpdatePrice(HttpRequest request)
    {
        long playerId = GetPlayerId(request);
        if (playerId <= 0)
        {
            return Results.Json(new { MFCGPPKIGPL = 2 }, statusCode: 401);
        }

        JsonElement? body = await ReadElementAsync(request);
        var store = LoadStore();
        InventionRecord? invention = Find(store, ReadLong(body, "inventionId", GetLongQuery(request, "inventionId", "id")));
        if (invention == null)
        {
            return Results.Json(new { MFCGPPKIGPL = 7 });
        }

        if (invention.CreatorPlayerId != playerId)
        {
            return Results.Json(new { MFCGPPKIGPL = 6 });
        }

        if (ReadOptionalLong(request, body, "price", out long price))
        {
            invention.Price = (int)Math.Clamp(price, int.MinValue, int.MaxValue);
            invention.ModifiedAt = DateTime.UtcNow;
            Persist(store);
        }

        return Results.Json(new { MFCGPPKIGPL = 0, Invention = InventionData(invention) });
    }

    private static async Task<IResult> HandleSetTags(HttpRequest request)
    {
        long playerId = GetPlayerId(request);
        if (playerId <= 0)
        {
            return Results.Json(new { MFCGPPKIGPL = 2 }, statusCode: 401);
        }

        JsonElement? body = await ReadElementAsync(request);
        var store = LoadStore();
        InventionRecord? invention = Find(store, ReadLong(body, "inventionId", GetLongQuery(request, "inventionId", "id")));
        if (invention == null)
        {
            return Results.Json(new { Result = -1, Tags = new List<string>() });
        }

        if (invention.CreatorPlayerId != playerId)
        {
            return Results.Json(new { Result = -1, Tags = new List<string>() });
        }

        var strings = new List<string>();
        if (body != null && body.Value.ValueKind == JsonValueKind.Object)
        {
            foreach (string key in new[] { "AutoTags", "CustomTags" })
            {
                foreach (JsonProperty property in body.Value.EnumerateObject())
                {
                    if (!string.Equals(property.Name, key, StringComparison.OrdinalIgnoreCase) || property.Value.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    foreach (JsonElement item in property.Value.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String && item.GetString() is string tag)
                        {
                            strings.Add(tag);
                        }
                    }
                }
            }
        }

        invention.Tags = strings;
        Persist(store);

        return Results.Json(new { Result = 0, Tags = strings });
    }

    private static async Task<IResult> HandleCheer(HttpRequest request)
    {
        long playerId = GetPlayerId(request);
        if (playerId <= 0)
        {
            return Results.Json(new { MFCGPPKIGPL = 2 }, statusCode: 401);
        }

        JsonElement? body = await ReadElementAsync(request);
        var store = LoadStore();
        InventionRecord? invention = Find(store, ReadLong(body, "inventionId", GetLongQuery(request, "inventionId", "id")));
        if (invention == null)
        {
            return Results.Json(new { MFCGPPKIGPL = 7 });
        }

        bool cheer = ReadBool(body, "cheer", true);
        invention.CheerCount = Math.Max(0, invention.CheerCount + (cheer ? 1 : -1));
        Persist(store);

        return Results.Json(new { MFCGPPKIGPL = 0, Invention = InventionData(invention) });
    }

    private static async Task<IResult> HandleDelete(HttpRequest request)
    {
        long playerId = GetPlayerId(request);
        if (playerId <= 0)
        {
            return Results.Json(new { MFCGPPKIGPL = 2 }, statusCode: 401);
        }

        JsonElement? body = await ReadElementAsync(request);
        long inventionId = ReadLong(body, "inventionId", GetLongQuery(request, "inventionId", "id"));
        var store = LoadStore();
        InventionRecord? invention = Find(store, inventionId);
        if (invention == null)
        {
            return Results.Json(new { MFCGPPKIGPL = 7 });
        }

        if (invention.CreatorPlayerId != playerId)
        {
            return Results.Json(new { MFCGPPKIGPL = 6 });
        }

        store.Inventions.Remove(invention);
        Persist(store);

        return Results.Json(new { success = true });
    }

    private static IResult HandleMine(HttpRequest request)
    {
        long playerId = GetPlayerId(request);
        if (playerId <= 0)
        {
            return Results.Json(new { MFCGPPKIGPL = 2 }, statusCode: 401);
        }

        var inventions = LoadStore().Inventions
            .Where(i => i.CreatorPlayerId == playerId)
            .Select(Summary)
            .ToList();

        return Results.Json(inventions);
    }

    private static IResult HandleSearch(HttpRequest request)
    {
        int skip = 0;
        int take = int.MaxValue;
        if (request.Query.TryGetValue("skip", out var skipValue) && int.TryParse(skipValue, out int parsedSkip))
        {
            skip = Math.Max(0, parsedSkip);
        }

        if (request.Query.TryGetValue("take", out var takeValue) && int.TryParse(takeValue, out int parsedTake))
        {
            take = Math.Max(0, parsedTake);
        }

        var inventions = LoadStore().Inventions
            .Skip(skip)
            .Take(take)
            .Select(Summary)
            .ToList();

        return Results.Json(inventions);
    }

    private static IResult HandleFeatured()
    {
        var inventions = LoadStore().Inventions
            .Where(i => i.IsPublished)
            .Select(Summary)
            .ToList();

        return Results.Json(inventions);
    }

    private static IResult HandleRoom(HttpRequest request)
    {
        long roomId = GetLongQuery(request, "id", "roomId");
        var inventions = LoadStore().Inventions
            .Where(i => i.CreationRoomId == roomId)
            .Select(Summary)
            .ToList();

        return Results.Json(inventions);
    }

    private static IResult HandleDetails(HttpRequest request)
    {
        var invention = Find(LoadStore(), GetLongQuery(request, "inventionId", "id"));
        if (invention == null)
        {
            return Results.NotFound();
        }

        return Results.Json(new
        {
            Tags = invention.Tags.Select(tag => new { Tag = tag, Type = 1 }).ToList()
        });
    }

    private static async Task<IResult> HandleBatch(HttpRequest request)
    {
        var ids = request.Query["id"]
            .SelectMany(value => value?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>())
            .Select(value => long.TryParse(value, out long id) ? id : 0)
            .Where(id => id > 0)
            .ToList();

        if (ids.Count == 0)
        {
            JsonElement? body = await ReadElementAsync(request);
            ids.AddRange(ReadIdList(body, "id"));
            ids.AddRange(ReadIdList(body, "InventionIds"));
            ids.AddRange(ReadIdList(body, "inventionIds"));
        }

        var store = LoadStore();
        var results = ids
            .Select(id => Find(store, id))
            .Where(invention => invention != null)
            .Select(invention => InventionData(invention!))
            .ToList();

        return Results.Json(results);
    }

    private static IResult HandleVersions(HttpRequest request)
    {
        var invention = Find(LoadStore(), GetLongQuery(request, "inventionId", "id"));
        if (invention == null)
        {
            return Results.Json(new List<object>());
        }

        return Results.Json(invention.Versions.Select(VersionData).ToList());
    }

    private static IResult HandleVersion(HttpRequest request)
    {
        var invention = Find(LoadStore(), GetLongQuery(request, "inventionId", "id"));
        int versionNumber = (int)GetLongQuery(request, "version");
        var version = invention?.Versions.FirstOrDefault(v => v.VersionNumber == versionNumber);
        if (version == null)
        {
            return Results.NotFound();
        }

        return Results.Json(VersionData(version));
    }

    private static IResult HandleFullLineageOwner(HttpRequest request)
    {
        long playerId = GetPlayerId(request);
        if (playerId <= 0)
        {
            return Results.Json(new { MFCGPPKIGPL = 2 }, statusCode: 401);
        }

        var invention = Find(LoadStore(), GetLongQuery(request, "id", "inventionId"));
        return Results.Json(invention != null && invention.CreatorPlayerId == playerId);
    }

    private sealed class InventionStore
    {
        public long NextInventionId { get; set; } = FirstInventionId;
        public List<InventionRecord> Inventions { get; set; } = new();
    }

    private sealed class InventionRecord
    {
        public long InventionId { get; set; }
        public long CreatorPlayerId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string ImageName { get; set; } = string.Empty;
        public int InstantiationCost { get; set; }
        public int LightsCost { get; set; }
        public int ChipsCost { get; set; }
        public int CloudVariablesCost { get; set; }
        public int AiCost { get; set; }
        public long CreationRoomId { get; set; } = -1;
        public List<long> ReferencedInventions { get; set; } = new();
        public int CreatorAccountRole { get; set; } = PublishPermission;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime ModifiedAt { get; set; } = DateTime.UtcNow;
        public int CurrentVersionNumber { get; set; } = 1;
        public int CheerCount { get; set; }
        public int NumDownloads { get; set; }
        public int NumPlayersHaveUsedInRoom { get; set; }
        public int Price { get; set; }
        public bool AllowTrial { get; set; } = true;
        public bool HideFromPlayer { get; set; }
        public bool IsPublished { get; set; }
        public bool IsAGInvention { get; set; }
        public bool IsCertifiedInvention { get; set; }
        public string ReplicationId { get; set; } = string.Empty;
        public List<string> Tags { get; set; } = new();
        public List<InventionVersionRecord> Versions { get; set; } = new();
    }

    private sealed class InventionVersionRecord
    {
        public long InventionId { get; set; }
        public int VersionNumber { get; set; }
        public string BlobName { get; set; } = string.Empty;
        public string ReplicationId { get; set; } = string.Empty;
        public int InstantiationCost { get; set; }
        public int LightsCost { get; set; }
        public int ChipsCost { get; set; }
        public int CloudVariablesCost { get; set; }
        public int AiCost { get; set; }
        public long CreationRoomId { get; set; } = -1;
        public List<long> ReferencedInventions { get; set; } = new();
    }
}
