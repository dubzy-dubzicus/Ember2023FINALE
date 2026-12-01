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
    private const int GeneralUsePermission = 20;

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

        // The 2023 Maker Pen details screen fetches the invention it is about
        // to preview/spawn through /v1/personaldetails/{id}. Without the route
        // it fell through to the 404 catch-all, the screen logged
        // "Failed to get personal invention details" and the preview stayed
        // blank even though the record and blob existed.
        app.MapGet("/api/inventions/v1/personaldetails/{inventionId:long}",
            (HttpRequest request, long inventionId) => HandlePersonalDetails(request, inventionId));
        app.MapGet("/api/inventions/v2/personaldetails/{inventionId:long}",
            (HttpRequest request, long inventionId) => HandlePersonalDetails(request, inventionId));
        app.MapGet("/api/inventions/v1/personaldetails",
            (HttpRequest request) => HandlePersonalDetails(request, GetLongQuery(request, "inventionId", "id")));
        app.MapGet("/api/inventions/v2/personaldetails",
            (HttpRequest request) => HandlePersonalDetails(request, GetLongQuery(request, "inventionId", "id")));

        // Same record, alternate read paths the client probes while opening the
        // details/palette UI.
        app.MapGet("/api/inventions/v1/get",
            (HttpRequest request) => HandleDetails(request));
        app.MapGet("/api/inventions/v2/get",
            (HttpRequest request) => HandleDetails(request));
        app.MapGet("/api/inventions/v1", (HttpRequest request) => HandleDetails(request));
        app.MapGet("/api/inventions/v2", (HttpRequest request) => HandleDetails(request));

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
        //
        // The Maker Pen palette fetches the saved recreation with GET on open.
        // When this route is missing the request 404s, the palette search model
        // receives null and throws, leaving every tab's grid blank (Shapes,
        // Swatches, Props, Inventions, Circuits). An empty object is the
        // correct answer for a player who has never saved a recreation.
        app.MapGet("/api/avatar/v3/recreation", () => Results.Json(new Dictionary<string, object>()));
        app.MapGet("/api/recreations/v1/save", () => Results.Json(new Dictionary<string, object>()));
        app.MapGet("/api/inventions/v1/upload", () => Results.Json(new Dictionary<string, object>()));
        app.MapMethods("/api/inventions/v1/upload", new[] { "POST", "PUT" }, HandleSave).DisableAntiforgery();

        // Invention blobs.
        //
        // The 2023 client builds the download URL as {CDN}/invention/{blobName},
        // but POST /upload writes the blob under wwwroot/room. Static files only
        // exposes that as /room/{blobName}, so the invention download 404'd and
        // both the spawn and the pre-spawn preview failed. Serve the room blobs
        // from the invention paths the client actually asks for.
        app.MapGet("/invention/{**filePath}", (string filePath) => ServeBlob(filePath));
        app.MapGet("/cdn/invention/{**filePath}", (string filePath) => ServeBlob(filePath));
    }

    private static IResult ServeBlob(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return Results.NotFound();
        }

        string normalized = filePath.Replace('\\', '/').TrimStart('/');
        if (normalized.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(normalized))
        {
            return Results.BadRequest();
        }

        // The client never asks for nested paths today, but tolerate the
        // room/invention prefix some builds used and keep the lookup inside a
        // fixed set of blob roots.
        string name = Path.GetFileName(normalized);
        if (string.IsNullOrWhiteSpace(name))
        {
            return Results.NotFound();
        }

        foreach (string root in new[] { "wwwroot/room", "wwwroot/invention", "wwwroot/cdn/invention", "wwwroot/cdn/room" })
        {
            string rootFull = Path.GetFullPath(root);
            string candidate = Path.GetFullPath(Path.Combine(rootFull, name));
            if (!candidate.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (File.Exists(candidate))
            {
                return Results.File(candidate, "application/octet-stream", enableRangeProcessing: true);
            }
        }

        return Results.NotFound();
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
            Console.WriteLine("(Inventions) save rejected: missing or invalid Authorization token");
            return Results.Json(new { MFCGPPKIGPL = 2 }, statusCode: 401);
        }

        JsonElement? body = await ReadElementAsync(request);
        string name = ReadString(body, "name");
        string description = ReadString(body, "description");
        string imageName = ReadString(body, "imageName");
        string blobName = ReadString(body, "inventionDataFilename");

        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(blobName))
        {
            Console.WriteLine($"(Inventions) save rejected: invalid params (player={playerId}, name='{name}', blob='{blobName}')");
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

    // ODJINNOKCFA is deserialised through the client's readable-name DTO
    // resolver, not the obfuscated field names used by the MJECFNEOIDO list
    // payloads. Returning the obfuscated names here leaves ALIAEDKFHHK null,
    // which makes the Maker Pen surface "Failure_Generic" even though the
    // invention was persisted. These are the same keys the 2023 server build
    // used for SaveInventionResponse.
    private static object SaveResponse(InventionRecord invention, InventionVersionRecord version)
        => new
        {
            Status = 0,
            Invention = InventionData(invention),
            InventionVersion = VersionData(version)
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
    {
        long blobSize = BlobSize(version.BlobName);
        string blobUrl = InventionBlobUrl(version.BlobName);
        int versionNumber = Math.Max(1, version.VersionNumber);

        return new
        {
            InventionId = version.InventionId,
            Id = version.InventionId,
            ReplicationId = version.ReplicationId,
            VersionNumber = versionNumber,
            Version = versionNumber,
            InventionVersionId = version.InventionId,
            VersionId = version.InventionId,
            BlobName = version.BlobName,
            DataBlob = version.BlobName,
            DataBlobName = version.BlobName,
            DataBlobPath = string.IsNullOrEmpty(version.BlobName) ? string.Empty : "invention/" + version.BlobName,
            ObjectDataFilename = version.BlobName,
            BlobHash = string.Empty,
            DataBlobHash = string.Empty,
            BlobSize = blobSize,
            DataBlobSize = blobSize,
            BlobUrl = blobUrl,
            DownloadUrl = blobUrl,
            InstantiationCost = version.InstantiationCost,
            LightsCost = version.LightsCost,
            ChipsCost = version.ChipsCost,
            CloudVariablesCost = version.CloudVariablesCost,
            AiCost = version.AiCost,
            CanSpawn = !string.IsNullOrEmpty(version.BlobName)
        };
    }

    private static string InventionBlobUrl(string blobName)
        => string.IsNullOrWhiteSpace(blobName)
            ? string.Empty
            : "/cdn/invention/" + Path.GetFileName(blobName);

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
        var store = LoadStore();
        var invention = Find(store, GetLongQuery(request, "inventionId", "id"));
        if (invention == null)
        {
            return Results.NotFound();
        }

        var payload = InventionPayload(invention);
        payload["Tags"] = TagList(invention);
        return Results.Json(payload);
    }

    // Response for /v1|v2/personaldetails/{id}. The 2023 details screen reads
    // both the readable invention fields and the nested Value/Invention object
    // (the same readable shape the save response already uses successfully), so
    // emit the readable projection at the top level and under both nested keys.
    // Unknown keys are ignored by the client's deserialiser, which lets a
    // single payload satisfy the readable and obfuscated contracts.
    private static IResult HandlePersonalDetails(HttpRequest request, long inventionId)
    {
        var store = LoadStore();
        var invention = Find(store, inventionId);
        if (invention == null)
        {
            return Results.NotFound(new { Success = false, Error = "invention_not_found" });
        }

        long playerId = GetPlayerId(request);
        bool isCreator = playerId > 0 && invention.CreatorPlayerId == playerId;

        InventionVersionRecord? version = CurrentVersion(invention);
        string blobName = version?.BlobName ?? string.Empty;
        string blobUrl = InventionBlobUrl(blobName);
        object? clientVersion = version == null ? null : VersionData(version);
        object client = InventionPayload(invention);

        // Wrapper shape matches the proven reference: readable permission and
        // version fields, the nested readable invention object under both
        // Value and Invention, and the blob metadata the preview downloads
        // before spawning. Extra keys are ignored by the client's
        // deserialiser, so the same payload also stays useful to the wire DTO.
        var payload = new Dictionary<string, object?>
        {
            ["InventionId"] = invention.InventionId,
            ["Id"] = invention.InventionId,
            ["IsCreator"] = isCreator,
            ["IsOwner"] = isCreator,
            ["IsSaved"] = isCreator,
            ["CanEdit"] = isCreator,
            ["CanDelete"] = isCreator,
            ["CanSpawn"] = version != null,
            ["Cheered"] = false,
            ["IsCheered"] = false,
            ["CheerCount"] = invention.CheerCount,
            ["IsPublished"] = invention.IsPublished,
            ["Version"] = Math.Max(1, invention.CurrentVersionNumber),
            ["DataBlob"] = blobName,
            ["DataBlobName"] = blobName,
            ["DataBlobPath"] = string.IsNullOrEmpty(blobName) ? string.Empty : "invention/" + blobName,
            ["Filename"] = blobName,
            ["ObjectDataFilename"] = blobName,
            ["DataBlobHash"] = string.Empty,
            ["DataBlobSize"] = BlobSize(blobName),
            ["DataBlobUrl"] = blobUrl,
            ["BlobUrl"] = blobUrl,
            ["DownloadUrl"] = blobUrl,
            ["CurrentVersion"] = clientVersion,
            ["InventionVersion"] = clientVersion,
            ["LatestVersion"] = clientVersion,
            ["Value"] = client,
            ["Invention"] = client
        };

        // Obfuscated MJECFNEOIDO/JBOFDIJGPBG fields, for clients that map the
        // invention through the wire DTO instead of the readable projection.
        foreach (var pair in Summary(invention))
        {
            payload.TryAdd(pair.Key, pair.Value);
        }

        if (version != null)
        {
            foreach (var pair in VersionWire(invention, version))
            {
                payload.TryAdd(pair.Key, pair.Value);
            }
        }

        return Results.Json(payload);
    }

    private static InventionVersionRecord? CurrentVersion(InventionRecord invention)
        => invention.Versions.FirstOrDefault(v => v.VersionNumber == Math.Max(1, invention.CurrentVersionNumber))
           ?? invention.Versions.OrderByDescending(v => v.VersionNumber).FirstOrDefault();

    private static List<object> TagList(InventionRecord invention)
        => invention.Tags.Select(tag => (object)new { Tag = tag, Type = 1 }).ToList();

    // Readable invention projection. Mirrors the save-response invention object
    // so a details/preview payload can never disagree with what was saved.
    private static Dictionary<string, object?> InventionPayload(InventionRecord invention)
    {
        InventionVersionRecord? version = CurrentVersion(invention);
        string blobName = version?.BlobName ?? string.Empty;

        long blobSize = BlobSize(blobName);
        string blobUrl = InventionBlobUrl(blobName);
        object? clientVersion = version == null ? null : VersionData(version);
        int versionNumber = Math.Max(1, invention.CurrentVersionNumber);

        return new Dictionary<string, object?>
        {
            ["InventionId"] = invention.InventionId,
            ["Id"] = invention.InventionId,
            ["ReplicationId"] = invention.ReplicationId,
            ["Name"] = invention.Name,
            ["InventionName"] = invention.Name,
            ["Description"] = invention.Description,
            ["CreatorAccountId"] = invention.CreatorPlayerId,
            ["CreatorPlayerId"] = invention.CreatorPlayerId,
            ["CreatorId"] = invention.CreatorPlayerId,
            ["CreatorPermission"] = PublishPermission,
            ["GeneralPermission"] = GeneralUsePermission,
            ["RoomId"] = invention.CreationRoomId,
            ["CreationRoomId"] = invention.CreationRoomId,
            ["ImageName"] = invention.ImageName,
            ["Image"] = invention.ImageName,
            ["PreviewImageName"] = invention.ImageName,
            ["DataBlob"] = blobName,
            ["DataBlobName"] = blobName,
            ["DataBlobPath"] = string.IsNullOrEmpty(blobName) ? string.Empty : "invention/" + blobName,
            ["Filename"] = blobName,
            ["ObjectDataFilename"] = blobName,
            ["ObjectDataBlob"] = blobName,
            ["DataBlobHash"] = string.Empty,
            ["ObjectDataBlobHash"] = string.Empty,
            ["BlobHash"] = string.Empty,
            ["DataBlobSize"] = blobSize,
            ["BlobSize"] = blobSize,
            ["DataBlobUrl"] = blobUrl,
            ["BlobUrl"] = blobUrl,
            ["DownloadUrl"] = blobUrl,
            ["HasValidObjects"] = version != null,
            ["InstantiationCost"] = version?.InstantiationCost ?? invention.InstantiationCost,
            ["LightsCost"] = version?.LightsCost ?? invention.LightsCost,
            ["ChipsCost"] = version?.ChipsCost ?? invention.ChipsCost,
            ["CloudVariablesCost"] = version?.CloudVariablesCost ?? invention.CloudVariablesCost,
            ["AiCost"] = version?.AiCost ?? invention.AiCost,
            ["Price"] = invention.Price,
            ["CheerCount"] = invention.CheerCount,
            ["NumDownloads"] = invention.NumDownloads,
            ["NumPlayersHaveUsedInRoom"] = invention.NumPlayersHaveUsedInRoom,
            ["Uses"] = invention.NumDownloads,
            ["IsPublished"] = invention.IsPublished,
            ["Published"] = invention.IsPublished,
            ["IsFeatured"] = false,
            ["Accessibility"] = 1,
            ["IsAGInvention"] = invention.IsAGInvention,
            ["IsCertifiedInvention"] = invention.IsCertifiedInvention,
            ["AllowTrial"] = invention.AllowTrial,
            ["HideFromPlayer"] = invention.HideFromPlayer,
            ["CurrentVersionNumber"] = versionNumber,
            ["Version"] = versionNumber,
            ["CurrentVersion"] = clientVersion,
            ["InventionVersion"] = clientVersion,
            ["LatestVersion"] = clientVersion,
            ["CanSpawn"] = version != null,
            ["Tags"] = invention.Tags,
            ["TagNames"] = invention.Tags,
            ["ReferencedInventions"] = invention.ReferencedInventions,
            ["ReferencedInventionIds"] = invention.ReferencedInventions,
            ["CreatedAt"] = invention.CreatedAt.ToString("O"),
            ["CreationDate"] = invention.CreatedAt.ToString("O"),
            ["FirstPublishedAt"] = invention.CreatedAt.ToString("O"),
            ["ModifiedAt"] = invention.ModifiedAt.ToString("O"),
            ["UpdatedAt"] = invention.ModifiedAt.ToString("O"),
            ["LastUpdated"] = invention.ModifiedAt.ToString("O")
        };
    }

    private static long BlobSize(string blobName)
    {
        if (string.IsNullOrWhiteSpace(blobName))
        {
            return 0;
        }

        try
        {
            string candidate = Path.Combine("wwwroot/room", Path.GetFileName(blobName));
            return File.Exists(candidate) ? new FileInfo(candidate).Length : 0;
        }
        catch (IOException)
        {
            return 0;
        }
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
