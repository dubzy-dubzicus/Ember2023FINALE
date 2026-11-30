using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace asdfasdf.APIs;

/// <summary>
/// Public GalNet website projections over the current Gallium server data.
/// This intentionally reads the live 2023 folders instead of restoring the old
/// Mocha database or controllers.
/// </summary>
public static class WebSiteApi
{
    private const string WebsiteDir = "ServerData/Website";
    private const string PhotoMetadataPath = WebsiteDir + "/PhotoMetadata.json";
    private const string SiteContentPath = WebsiteDir + "/SiteContent.json";
    private const string RoomPlaceholder = "/recnet/room-placeholder.svg";

    private static readonly JsonSerializerOptions ReadOptions = new(JsonSerializerDefaults.Web);
    private static readonly Regex SafeFileName = new(@"^[A-Za-z0-9][A-Za-z0-9_.-]{0,180}$", RegexOptions.Compiled);
    private static readonly Regex GuidPhotoName = new(@"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\.(jpg|jpeg|png)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static void Init(WebApplication app)
    {
        app.MapGet("/recnet/mocha", () => ServePage(app, "mocha.html"));
        app.MapGet("/recnet/developer", () => ServePage(app, "developer.html"));
        app.MapGet("/recnet/privacy", () => ServePage(app, "privacy.html"));
        app.MapGet("/recnet/tos", () => ServePage(app, "tos.html"));
        app.MapGet("/privacy", () => ServePage(app, "privacy.html"));
        app.MapGet("/tos", () => ServePage(app, "tos.html"));

        app.MapGet("/recnet/api/status", () => Results.Ok(new
        {
            status = "online",
            rooms = ParseRooms().Count,
            photos = ParsePhotos().Count,
            registeredPlayers = Math.Max(CountAccountFiles(), CountCachedAccounts()),
            onlinePlayers = Auth.currentUsers?.Count ?? 0,
            connectedSockets = Auth.currentUsers?.Count ?? 0
        }));

        app.MapGet("/recnet/api/rooms", (string? search) => Results.Ok(ListRooms(search)));
        app.MapGet("/recnet/api/rooms/{id}", (string id) =>
        {
            var room = FindRoom(id);
            return room is null
                ? Results.Json(new { error = "Room not found." }, statusCode: 404)
                : Results.Ok(MapRoomDetail(room));
        });

        app.MapGet("/recnet/api/users", (string? search) => Results.Ok(ListUsers(search)));
        app.MapGet("/recnet/api/users/{id}", (string id) =>
        {
            if (!int.TryParse(id, out int accountId))
                return Results.Json(new { error = "Invalid account ID." }, statusCode: 400);

            var user = GetUser(accountId);
            return user is null
                ? Results.Json(new { error = "Player not found." }, statusCode: 404)
                : Results.Ok(MapUserProfile(user));
        });

        app.MapGet("/recnet/api/photos/newest", (int? take) => Results.Ok(ListPhotos(take ?? 24)));
        app.MapGet("/recnet/api/photos/detail", (string? path) =>
        {
            var photo = FindPhoto(path);
            return photo is null
                ? Results.Json(new { error = "Photo not found." }, statusCode: 404)
                : Results.Ok(MapPhotoDetail(photo));
        });

        app.MapGet("/recnet/api/events", () => Results.Ok(GetEvents()));
        app.MapGet("/recnet/api/announcements", () => Results.Ok(GetAnnouncements()));
        app.MapGet("/recnet/api/shop", () => Results.Ok(GetShop()));

        // The site can browse server data, but website sign-in is deliberately
        // not connected to in-game identity. Return JSON instead of a bare 404
        // so the UI can show its own message.
        app.MapGet("/recnet/api/auth/me", () => Results.Json(new { error = "Website sign-in is not connected." }, statusCode: 401));
        app.MapPost("/recnet/api/auth/login", () => Results.Json(new { error = "Website sign-in is not connected to in-game accounts yet." }, statusCode: 401));
        app.MapPost("/recnet/api/auth/register", () => Results.Json(new { error = "Website sign-up is not connected to in-game accounts yet." }, statusCode: 401));
        app.MapPost("/recnet/api/auth/logout", () => Results.Ok(new { success = true }));
        app.MapPost("/recnet/api/photos/cheer", () => Results.Json(new { error = "Sign in is required to cheer photos." }, statusCode: 401));
        app.MapPost("/recnet/api/photos/comments", () => Results.Json(new { error = "Sign in is required to comment on photos." }, statusCode: 401));
    }

    private static IResult ServePage(WebApplication app, string fileName)
    {
        string webRoot = app.Environment.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
        string path = Path.Combine(webRoot, "recnet", fileName);
        return File.Exists(path)
            ? Results.File(path, "text/html; charset=utf-8")
            : Results.NotFound();
    }

    // ---------- rooms ----------

    private static List<object> ListRooms(string? search)
    {
        IEnumerable<RoomInfo> rooms = ParseRooms()
            .Where(r => !r.ExcludeFromLists && !r.ExcludeFromSearch);

        if (!string.IsNullOrWhiteSpace(search))
        {
            string term = search.Trim();
            rooms = rooms.Where(r =>
                Contains(r.Name, term) ||
                Contains(r.Description, term) ||
                r.Tags.Any(t => Contains(t, term)) ||
                Contains(CreatorName(r.CreatorAccountId), term));
        }

        return rooms
            .OrderByDescending(r => r.Visits)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(MapRoomSummary)
            .ToList<object>();
    }

    private static RoomInfo? FindRoom(string id)
    {
        var rooms = ParseRooms();
        if (int.TryParse(id, out int numeric))
            return rooms.FirstOrDefault(r => r.RoomId == numeric);

        return rooms.FirstOrDefault(r => string.Equals(r.Name, id, StringComparison.OrdinalIgnoreCase));
    }

    private static object MapRoomSummary(RoomInfo r) => new
    {
        roomId = r.RoomId,
        name = r.Name,
        description = r.Description,
        image = ImageUrl(r.ImageName),
        creatorName = CreatorName(r.CreatorAccountId),
        accessibility = AccessibilityName(r.Accessibility),
        stats = new
        {
            visits = r.Visits,
            cheers = r.Cheers
        },
        maxPlayers = r.MaxPlayers
    };

    private static object MapRoomDetail(RoomInfo r) => new
    {
        roomId = r.RoomId,
        name = r.Name,
        description = r.Description,
        image = ImageUrl(r.ImageName),
        isRRO = r.IsRRO,
        creatorAccountId = r.CreatorAccountId,
        creatorName = CreatorName(r.CreatorAccountId),
        tags = r.Tags,
        accessibility = AccessibilityName(r.Accessibility),
        supportsJuniors = r.SupportsJuniors,
        isDorm = r.IsDorm,
        stats = new
        {
            visits = r.Visits,
            visitors = r.Visitors,
            cheers = r.Cheers,
            favorites = r.Favorites
        },
        maxPlayers = r.MaxPlayers,
        createdAt = r.CreatedAt,
        state = StateName(r.State),
        subRooms = Enumerable.Range(0, r.SubRoomCount).Select(_ => new { }).ToList()
    };

    private static List<RoomInfo> ParseRooms()
    {
        var rooms = new List<RoomInfo>();
        if (!Directory.Exists("ServerData/Rooms"))
            return rooms;

        foreach (string directory in Directory.GetDirectories("ServerData/Rooms"))
        {
            string file = Path.Combine(directory, "info.json");
            if (!File.Exists(file))
                continue;

            using var doc = LoadJson(file);
            if (doc is null)
                continue;

            JsonElement root = doc.RootElement;
            var room = new RoomInfo
            {
                RoomId = GetInt(root, "RoomId"),
                Name = GetString(root, "Name") ?? Path.GetFileName(directory),
                Description = GetString(root, "Description") ?? string.Empty,
                ImageName = GetString(root, "ImageName") ?? string.Empty,
                CreatorAccountId = GetInt(root, "CreatorAccountId"),
                State = GetInt(root, "State"),
                Accessibility = GetInt(root, "Accessibility", 1),
                IsRRO = GetBool(root, "IsRRO"),
                SupportsJuniors = GetBool(root, "SupportsJuniors"),
                IsDorm = GetBool(root, "IsDorm"),
                ExcludeFromLists = GetBool(root, "ExcludeFromLists"),
                ExcludeFromSearch = GetBool(root, "ExcludeFromSearch"),
                CreatedAt = GetDate(root, "CreatedAt", DateTime.UtcNow),
                MaxPlayers = GetInt(root, "MaxPlayers", 1)
            };

            if (TryProp(root, "Stats", out JsonElement stats) && stats.ValueKind == JsonValueKind.Object)
            {
                room.Visits = GetInt(stats, "VisitCount");
                room.Visitors = GetInt(stats, "VisitorCount");
                room.Cheers = GetInt(stats, "CheerCount");
                room.Favorites = GetInt(stats, "FavoriteCount");
            }

            if (TryProp(root, "Tags", out JsonElement tags) && tags.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement tag in tags.EnumerateArray())
                {
                    string? name = GetString(tag, "Tag");
                    if (!string.IsNullOrWhiteSpace(name))
                        room.Tags.Add(name);
                }
            }

            if (TryProp(root, "SubRooms", out JsonElement subRooms) && subRooms.ValueKind == JsonValueKind.Array)
                room.SubRoomCount = subRooms.GetArrayLength();

            rooms.Add(room);
        }

        return rooms;
    }

    // ---------- users ----------

    private static List<object> ListUsers(string? search)
    {
        var photoCounts = ParsePhotos()
            .Where(p => p.OwnerAccountId.HasValue)
            .GroupBy(p => p.OwnerAccountId!.Value)
            .ToDictionary(g => g.Key, g => g.Count());

        IEnumerable<UserInfo> users = ParseUsers();
        if (!string.IsNullOrWhiteSpace(search))
        {
            string term = search.Trim();
            users = users.Where(u =>
                Contains(u.DisplayName, term) ||
                Contains(u.Username, term) ||
                u.AccountId.ToString(CultureInfo.InvariantCulture).Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return users
            .OrderBy(u => u.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(u => MapUserSummary(u, photoCounts.GetValueOrDefault(u.AccountId)))
            .ToList<object>();
    }

    private static object MapUserProfile(UserInfo user)
    {
        var photos = ParsePhotos()
            .Where(p => p.OwnerAccountId == user.AccountId)
            .OrderByDescending(p => p.TakenAt)
            .Select(MapPhoto)
            .ToList<object>();

        return new
        {
            accountId = user.AccountId,
            profileImage = ImageUrl(user.ProfileImage),
            bannerImage = ImageUrl(user.BannerImage),
            displayName = DisplayName(user),
            username = user.Username,
            hasRRPlus = false,
            level = 0,
            photoCount = photos.Count,
            roles = Array.Empty<string>(),
            verified = false,
            bio = string.Empty,
            createdAt = user.CreatedAt,
            photos
        };
    }

    private static object MapUserSummary(UserInfo user, int photoCount) => new
    {
        accountId = user.AccountId,
        profileImage = ImageUrl(user.ProfileImage),
        verified = false,
        displayName = DisplayName(user),
        username = user.Username,
        hasRRPlus = false,
        level = 0,
        photoCount,
        bio = string.Empty
    };

    private static List<UserInfo> ParseUsers()
    {
        var users = new List<UserInfo>();
        if (!Directory.Exists("ServerData/Accounts"))
            return users;

        foreach (string directory in Directory.GetDirectories("ServerData/Accounts"))
        {
            if (!int.TryParse(Path.GetFileName(directory), out int accountId))
                continue;

            string file = Path.Combine(directory, "user.json");
            if (!File.Exists(file))
                continue;

            using var doc = LoadJson(file);
            if (doc is null)
                continue;

            JsonElement root = doc.RootElement;
            users.Add(new UserInfo
            {
                AccountId = accountId,
                Username = GetString(root, "username") ?? $"player{accountId}",
                DisplayName = GetString(root, "displayName") ?? string.Empty,
                ProfileImage = GetString(root, "profileImage") ?? "DefaultProfileImage.png",
                BannerImage = GetString(root, "bannerImage") ?? "DefaultProfileImage.png",
                CreatedAt = GetDate(root, "createdAt", DateTime.UtcNow)
            });
        }

        return users;
    }

    private static UserInfo? GetUser(int accountId) => ParseUsers().FirstOrDefault(u => u.AccountId == accountId);

    private static object? MapOwner(UserInfo? user) => user is null ? null : new
    {
        accountId = user.AccountId,
        displayName = DisplayName(user),
        username = user.Username,
        profileImage = ImageUrl(user.ProfileImage),
        verified = false,
        hasRRPlus = false
    };

    // ---------- photos ----------

    private static List<object> ListPhotos(int take)
    {
        int count = Math.Clamp(take, 1, 100);
        return ParsePhotos()
            .OrderByDescending(p => p.TakenAt)
            .Take(count)
            .Select(MapPhoto)
            .ToList<object>();
    }

    private static PhotoInfo? FindPhoto(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        string clean = path.Trim().Replace('\\', '/');
        if (!SafeFileName.IsMatch(clean))
            return null;

        return ParsePhotos().FirstOrDefault(p => string.Equals(p.Path, clean, StringComparison.OrdinalIgnoreCase));
    }

    private static object MapPhoto(PhotoInfo photo) => new
    {
        path = photo.Path,
        url = ImageUrl(photo.Path),
        takenAt = photo.TakenAt,
        owner = MapOwner(photo.OwnerAccountId.HasValue ? GetUser(photo.OwnerAccountId.Value) : null)
    };

    private static object MapPhotoDetail(PhotoInfo photo) => new
    {
        path = photo.Path,
        url = ImageUrl(photo.Path),
        takenAt = photo.TakenAt,
        owner = MapOwner(photo.OwnerAccountId.HasValue ? GetUser(photo.OwnerAccountId.Value) : null),
        cheerCount = photo.CheerCount,
        cheered = false,
        comments = photo.Comments
            .OrderBy(c => c.CreatedAt)
            .Select(c => new
            {
                text = c.Text,
                createdAt = c.CreatedAt,
                author = MapOwner(c.AuthorAccountId.HasValue ? GetUser(c.AuthorAccountId.Value) : null)
            })
            .ToList()
    };

    private static List<PhotoInfo> ParsePhotos()
    {
        var photos = new List<PhotoInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using (var doc = LoadJson(PhotoMetadataPath))
        {
            if (doc is not null && TryProp(doc.RootElement, "Photos", out JsonElement entries) && entries.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement entry in entries.EnumerateArray())
                {
                    string? path = GetString(entry, "path");
                    if (string.IsNullOrWhiteSpace(path) || !SafeFileName.IsMatch(path))
                        continue;
                    if (!File.Exists(Path.Combine("wwwroot", path)))
                        continue;

                    var photo = new PhotoInfo
                    {
                        Path = path,
                        OwnerAccountId = GetOptionalInt(entry, "ownerAccountId"),
                        TakenAt = GetDate(entry, "takenAt", DateTime.UtcNow),
                        CheerCount = GetInt(entry, "cheerCount")
                    };

                    if (TryProp(entry, "comments", out JsonElement comments) && comments.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement comment in comments.EnumerateArray())
                        {
                            string text = GetString(comment, "text") ?? string.Empty;
                            if (string.IsNullOrWhiteSpace(text))
                                continue;

                            photo.Comments.Add(new PhotoCommentInfo
                            {
                                Text = text,
                                CreatedAt = GetDate(comment, "createdAt", DateTime.UtcNow),
                                AuthorAccountId = GetOptionalInt(comment, "authorAccountId")
                            });
                        }
                    }

                    photos.Add(photo);
                    seen.Add(path);
                }
            }
        }

        if (Directory.Exists("wwwroot"))
        {
            var imageFiles = new[] { "*.jpg", "*.jpeg", "*.png" }
                .SelectMany(pattern => Directory.GetFiles("wwwroot", pattern));

            foreach (string file in imageFiles)
            {
                string name = Path.GetFileName(file);
                if (!GuidPhotoName.IsMatch(name) || !seen.Add(name))
                    continue;

                photos.Add(new PhotoInfo
                {
                    Path = name,
                    TakenAt = File.GetCreationTimeUtc(file)
                });
            }
        }

        return photos;
    }

    // ---------- events, announcements, shop ----------

    private static List<object> GetEvents()
    {
        var content = LoadSiteContent();
        if (content.Events is null)
            return new List<object>();

        return content.Events
            .OrderBy(e => e.StartsAt)
            .Select(e => new
            {
                id = e.Id,
                pinned = e.Pinned,
                image = string.IsNullOrWhiteSpace(e.Image) ? ImageUrl(e.ImageName) : e.Image,
                startsAt = e.StartsAt,
                title = string.IsNullOrWhiteSpace(e.Title) ? "Community event" : e.Title,
                description = e.Description ?? string.Empty
            })
            .ToList<object>();
    }

    private static List<object> GetAnnouncements()
    {
        var content = LoadSiteContent();
        var announcements = new List<object>();

        if (content.Announcements is not null)
        {
            announcements.AddRange(content.Announcements
                .Where(a => a.Published)
                .OrderByDescending(a => a.UpdatedAt == default ? a.CreatedAt : a.UpdatedAt)
                .Select(a => new
                {
                    id = a.Id,
                    kind = string.IsNullOrWhiteSpace(a.Kind) ? "info" : a.Kind.ToLowerInvariant(),
                    pinned = a.Pinned,
                    published = a.Published,
                    createdAt = a.CreatedAt,
                    updatedAt = a.UpdatedAt == default ? a.CreatedAt : a.UpdatedAt,
                    title = string.IsNullOrWhiteSpace(a.Title) ? "Announcement" : a.Title,
                    bodyMarkdown = a.BodyMarkdown ?? string.Empty,
                    authorName = string.IsNullOrWhiteSpace(a.AuthorName) ? "Gallium" : a.AuthorName
                }));
        }

        if (announcements.Count == 0)
        {
            string body = "Gallium is online.";
            using var board = LoadJson("communityboard.json");
            if (board is not null && TryProp(board.RootElement, "CurrentAnnouncement", out JsonElement current) && current.ValueKind == JsonValueKind.Object)
            {
                body = GetString(current, "Message") ?? body;
                string? url = GetString(current, "MoreInfoUrl");
                if (!string.IsNullOrWhiteSpace(url))
                    body += $"\n\n[More information]({url})";
            }

            announcements.Add(new
            {
                id = 1,
                kind = "info",
                pinned = true,
                published = true,
                createdAt = DateTime.UtcNow,
                updatedAt = DateTime.UtcNow,
                title = "Server announcement",
                bodyMarkdown = body,
                authorName = "Gallium"
            });
        }

        return announcements;
    }

    private static object GetShop()
    {
        using var doc = LoadJson("giftdrop.json");
        if (doc is null || !TryProp(doc.RootElement, "StoreItems", out JsonElement items) || items.ValueKind != JsonValueKind.Array)
        {
            return new
            {
                balance = (int?)null,
                nextRefresh = DateTime.UtcNow.AddDays(1),
                loggedIn = false,
                items = Array.Empty<object>()
            };
        }

        DateTime nextRefresh = GetDate(doc.RootElement, "NextUpdate", DateTime.UtcNow.AddDays(1));
        var ranked = new List<(object Item, bool Featured, int Stars, string Name)>();

        foreach (JsonElement item in items.EnumerateArray())
        {
            int sku = GetInt(item, "PurchasableItemId");
            if (sku <= 0 || !TryProp(item, "GiftDrop", out JsonElement gift) || gift.ValueKind != JsonValueKind.Object)
                continue;

            string name = GetString(gift, "FriendlyName") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name))
                continue;

            int price = 0;
            if (TryProp(item, "Prices", out JsonElement prices) && prices.ValueKind == JsonValueKind.Array && prices.GetArrayLength() > 0)
                price = GetInt(prices[0], "Price");

            int stars = RarityToStars(GetInt(gift, "Rarity"));
            ranked.Add((new
            {
                skuId = sku,
                friendlyName = name,
                price,
                stars,
                thumbnailUrl = (string?)null,
                owned = false
            }, GetBool(item, "IsFeatured"), stars, name));
        }

        var shopItems = ranked
            .OrderByDescending(x => x.Featured)
            .ThenByDescending(x => x.Stars)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Take(24)
            .Select(x => x.Item)
            .ToList<object>();

        return new
        {
            balance = (int?)null,
            nextRefresh,
            loggedIn = false,
            items = shopItems
        };
    }

    private static SiteContentDto LoadSiteContent()
    {
        using var doc = LoadJson(SiteContentPath);
        if (doc is null)
            return new SiteContentDto();

        try
        {
            return JsonSerializer.Deserialize<SiteContentDto>(doc.RootElement.GetRawText(), ReadOptions) ?? new SiteContentDto();
        }
        catch
        {
            return new SiteContentDto();
        }
    }

    // ---------- shared helpers ----------

    private static JsonDocument? LoadJson(string path)
    {
        if (!File.Exists(path))
            return null;

        try
        {
            return JsonDocument.Parse(File.ReadAllText(path));
        }
        catch
        {
            return null;
        }
    }

    private static bool TryProp(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out value))
            return true;

        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static string? GetString(JsonElement element, string name) =>
        TryProp(element, name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int GetInt(JsonElement element, string name, int fallback = 0)
    {
        if (!TryProp(element, name, out JsonElement value))
            return fallback;

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number))
            return number;

        if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out number))
            return number;

        return fallback;
    }

    private static int? GetOptionalInt(JsonElement element, string name)
    {
        if (!TryProp(element, name, out JsonElement value))
            return null;

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number))
            return number;

        if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out number))
            return number;

        return null;
    }

    private static bool GetBool(JsonElement element, string name)
    {
        if (!TryProp(element, name, out JsonElement value))
            return false;

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => value.TryGetInt32(out int number) && number != 0,
            JsonValueKind.String => bool.TryParse(value.GetString(), out bool parsed) && parsed,
            _ => false
        };
    }

    private static DateTime GetDate(JsonElement element, string name, DateTime fallback)
    {
        string? value = GetString(element, name);
        if (string.IsNullOrWhiteSpace(value))
            return fallback;

        return DateTime.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime parsed)
            ? parsed
            : fallback;
    }

    private static bool Contains(string value, string term) =>
        value.Contains(term, StringComparison.OrdinalIgnoreCase);

    private static string DisplayName(UserInfo user) =>
        string.IsNullOrWhiteSpace(user.DisplayName) ? user.Username : user.DisplayName;

    private static string CreatorName(int accountId)
    {
        if (accountId <= 0)
            return "Gallium";

        var user = GetUser(accountId);
        return user is null ? $"Player #{accountId}" : DisplayName(user);
    }

    private static string AccessibilityName(int accessibility) => accessibility switch
    {
        0 => "Private",
        1 => "Public",
        2 => "Unlisted",
        _ => "Public"
    };

    private static string StateName(int state) => state switch
    {
        0 => "Published",
        1 => "Unpublished",
        2 => "Pending",
        _ => $"State {state}"
    };

    private static int RarityToStars(int rarity) => rarity switch
    {
        >= 50 => 5,
        >= 30 => 4,
        >= 20 => 3,
        >= 10 => 2,
        _ => 1
    };

    private static string ImageUrl(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return RoomPlaceholder;

        string clean = name.Replace('\\', '/');
        if (clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return clean;

        if (clean.Equals("png", StringComparison.OrdinalIgnoreCase) ||
            clean.Contains("..", StringComparison.Ordinal) ||
            clean.StartsWith("/", StringComparison.Ordinal))
            return RoomPlaceholder;

        string path = string.Join('/', clean
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(Uri.EscapeDataString));

        return string.IsNullOrEmpty(path) ? RoomPlaceholder : "/img/" + path;
    }

    private static int CountAccountFiles()
    {
        if (!Directory.Exists("ServerData/Accounts"))
            return 0;

        return Directory.GetDirectories("ServerData/Accounts")
            .Count(d => File.Exists(Path.Combine(d, "user.json")));
    }

    private static int CountCachedAccounts() =>
        Directory.Exists("ServerData/CachedAccounts")
            ? Directory.GetFiles("ServerData/CachedAccounts", "*.json").Length
            : 0;

    private sealed class RoomInfo
    {
        public int RoomId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string ImageName { get; set; } = string.Empty;
        public int CreatorAccountId { get; set; }
        public int State { get; set; }
        public int Accessibility { get; set; }
        public bool IsRRO { get; set; }
        public bool SupportsJuniors { get; set; }
        public bool IsDorm { get; set; }
        public bool ExcludeFromLists { get; set; }
        public bool ExcludeFromSearch { get; set; }
        public DateTime CreatedAt { get; set; }
        public int MaxPlayers { get; set; }
        public int Visits { get; set; }
        public int Visitors { get; set; }
        public int Cheers { get; set; }
        public int Favorites { get; set; }
        public List<string> Tags { get; } = new();
        public int SubRoomCount { get; set; }
    }

    private sealed class UserInfo
    {
        public int AccountId { get; set; }
        public string Username { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string ProfileImage { get; set; } = string.Empty;
        public string BannerImage { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
    }

    private sealed class PhotoInfo
    {
        public string Path { get; set; } = string.Empty;
        public int? OwnerAccountId { get; set; }
        public DateTime TakenAt { get; set; }
        public int CheerCount { get; set; }
        public List<PhotoCommentInfo> Comments { get; } = new();
    }

    private sealed class PhotoCommentInfo
    {
        public string Text { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public int? AuthorAccountId { get; set; }
    }

    public sealed class SiteContentDto
    {
        public List<EventDto>? Events { get; set; }
        public List<AnnouncementDto>? Announcements { get; set; }
    }

    public sealed class EventDto
    {
        public int Id { get; set; }
        public bool Pinned { get; set; }
        public string? Image { get; set; }
        public string? ImageName { get; set; }
        public DateTime StartsAt { get; set; }
        public string? Title { get; set; }
        public string? Description { get; set; }
    }

    public sealed class AnnouncementDto
    {
        public int Id { get; set; }
        public string? Kind { get; set; }
        public bool Pinned { get; set; }
        public bool Published { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
        public string? Title { get; set; }
        public string? BodyMarkdown { get; set; }
        public string? AuthorName { get; set; }
    }
}
