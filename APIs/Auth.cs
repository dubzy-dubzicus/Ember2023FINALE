using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;

namespace asdfasdf.APIs;

public static class Auth
{
    private const string PublicUrl = "https://ember.tail298318.ts.net";
    private const string TokenLocation = "/auth/connect/token";
    private static readonly object AccountLock = new();
    private static readonly object UsersLock = new();

    public static List<LoggedInUser> currentUsers;

    public static void Init(WebApplication app)
    {
        currentUsers = new();

        if (File.Exists("ServerData/LoggedInUsers.json"))
        {
            currentUsers = JsonSerializer.Deserialize<List<LoggedInUser>>(File.ReadAllText("ServerData/LoggedInUsers.json")) ?? new();
        }

        DeduplicateUsers();

        app.MapPost("/connect/deviceauthorization", async (HttpRequest request) =>
        {
            var a = await request.ReadFormAsync();
            var clientId = a.ElementAt(0);
            var clientSecret = a.ElementAt(1);

            app.Logger.LogWarning($"(Auth) /connect/deviceauthorization STUB\n{clientId}\n{clientSecret}");

            DeviceAuthorizationResponse response = new()
            {
                device_code = "stub",
                user_code = "stub",
                verification_uri = PublicUrl + "/other/deviceauth.html",
                verification_uri_complete = PublicUrl + "/other/deviceauth.html",
                expires_in = 69420,
                interval = 5
            };

            return Results.Created("/connect/deviceauthorization", response);
        });

        IResult HandleToken(
            [FromForm] string? client_id,
            [FromForm] string? grant_type,
            [FromForm] string? platform_id,
            [FromForm] string? username,
            [FromForm] string? password,
            [FromForm] string? nonce,
            [FromForm] string? login_token,
            [FromForm] string? device_id,
            [FromForm] int? device_class,
            HttpRequest request)
        {
            device_class ??= 0;
            grant_type ??= string.Empty;

            // Capture the exact login request shape (key names only, no secret
            // values) so a first Quest login can be diagnosed from the log.
            string formKeys = request.HasFormContentType ? string.Join(",", request.Form.Keys) : "(no-form)";
            string headerNonce = request.Headers["X-EMBER-Nonce"].ToString();
            string effectiveNonce = string.IsNullOrWhiteSpace(nonce) ? headerNonce : nonce;
            app.Logger.LogInformation(
                $"(Auth) token request ct={request.ContentType} keys=[{formKeys}] grant={grant_type} client={client_id ?? ""} platform_id={platform_id ?? ""} device_id={(string.IsNullOrEmpty(device_id) ? "" : "present")} has_nonce={!string.IsNullOrWhiteSpace(effectiveNonce)} has_login_token={!string.IsNullOrEmpty(login_token)}");

            if (string.Equals(client_id, "recroom.studio", StringComparison.OrdinalIgnoreCase))
            {
                device_class = 0;

                TokenResponse tokenrrs = BuildTokenResponse();
                CachedAccount accountrrs = EnsureCachedAccount("76561198376170927");
                AddLoggedInUser(tokenrrs.access_token, accountrrs, device_class.Value, preservePresence: false);

                return Results.Created(TokenLocation, tokenrrs);
            }

            // The patched 2023 client sends grant_type=password plus the Steam
            // ID in X-EMBER-SteamId. Older clients send platform_id instead.
            // Quest first-run may send grant_type=create_account with the
            // Oculus platform_id; treat that like a password grant so the
            // account is provisioned for that platform identity. A platform id
            // is still required, so a plain username/password signup (no
            // platform id) is not silently turned into a platform account.
            string? platformId = platform_id;
            bool isCreateAccount = string.Equals(grant_type, "create_account", StringComparison.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(platformId) &&
                (string.Equals(grant_type, "password", StringComparison.OrdinalIgnoreCase) || isCreateAccount))
            {
                platformId = request.Headers["X-EMBER-SteamId"].ToString();
            }

            if (string.IsNullOrWhiteSpace(platformId) && !isCreateAccount)
            {
                platformId = username;
            }

            if (string.IsNullOrWhiteSpace(platformId))
            {
                return Results.BadRequest(new
                {
                    error = "invalid_request",
                    error_description = "platform_id or X-EMBER-SteamId is required (form keys: " + formKeys + ")"
                });
            }

            if (IsSentinelValue(platformId) || (!string.IsNullOrWhiteSpace(effectiveNonce) && IsSentinelValue(effectiveNonce)))
            {
                return Results.BadRequest(new
                {
                    error = "invalid_grant",
                    error_description = "sentinel identity/nonce is not accepted"
                });
            }

            app.Logger.LogInformation($"(Auth) token grant={grant_type} client={client_id ?? ""} platform={platformId}");

            TokenResponse token = BuildTokenResponse();
            CachedAccount account = EnsureCachedAccount(platformId);
            // A token refresh happens inside a live game session. Reuse the
            // existing session entry and keep its room presence, otherwise the
            // next presence heartbeat reports no room and the client force
            // returns the player to their dorm ("presence out-of-sync").
            bool preservePresence = string.Equals(grant_type, "refresh_token", StringComparison.OrdinalIgnoreCase);
            AddLoggedInUser(token.access_token, account, device_class.Value, preservePresence);

            return Results.Created(TokenLocation, token);
        }

        // Canonical route used by the client patch, plus the original route for
        // anything already cached against it.
        app.MapPost("/auth/connect/token", HandleToken).DisableAntiforgery();
        app.MapPost("/connect/token", HandleToken).DisableAntiforgery();

        IResult HandleCachedLogin(int platform, string platformId)
        {
            if (IsSentinelValue(platformId))
            {
                return Results.BadRequest(new { error = "invalid_request", error_description = "sentinel identity is not accepted" });
            }

            CachedAccount cachedAccount = EnsureCachedAccount(platformId);

            // The client's platform enum is one lower than ours (its All is -1,
            // ours is 0), so the value in the URL is already what it expects
            // back. Echo it instead of the stored All marker so an Oculus
            // lookup (1) is not reported to the client as Steam (0).
            CachedAccount response = new()
            {
                AccountId = cachedAccount.AccountId,
                LastLoginTime = cachedAccount.LastLoginTime,
                Platform = (PlatformType)platform,
                PlatformId = cachedAccount.PlatformId,
                RequirePassword = cachedAccount.RequirePassword
            };

            return Results.Ok(new List<CachedAccount> { response });
        }

        // The client requests cachedlogin/forplatformid/{platform}/{id}; the
        // platform is part of the path (0 = Steam, 1 = Oculus on Quest).
        app.MapGet("/cachedlogin/forplatformid/{platform:int}/{platformId}", HandleCachedLogin);

        app.MapPost("/cachedlogin/forplatformids", () =>
        {
            app.Logger.LogWarning("(Auth) /cachedlogin/forplatformids STUB");

            return "[]";
        });

        app.MapGet("privileges/me/restrictions", () =>
        {
            app.Logger.LogWarning("(Auth) /privileges/me/restrictions STUB");

            return "[]";
        });

        app.MapGet("/eac/challenge", () =>
        {
            return "\"AQAAAOmBNw8TMlSZs9NsuyGxsU7WMoKVcieTW8IyoSMEGcbTIPg7DZ4JGZTCfg4b1h58FOOkM7r0LUhRVwlq8wo528o3LR9g/kHzlrVJA6H0+HaYTQzjKEe+zl5/VupqSXk8PXQ0BlNiRED3x5YMCGiM+F0fYmd0NU4K0d5hY+A=\"";
        });

        app.MapPost("/account/recoverpassword", () =>
        {
            app.Logger.LogWarning("(Auth) /account/recoverpassword STUB");

            ApiResponseNoValue response = new()
            {
                error = "Lemres",
                error_id = "id",
                success = false
            };

            return Results.Created("/account/recoverpassword", response);
        });

        // Legacy?
        app.MapGet("/api/settings/v2", () =>
        {
            app.Logger.LogWarning("(API) /api/settings/v2 STUB");

            return File.ReadAllText("DefaultPlayerSettings.json");
        });

        // Legacy?
        app.MapPost("/api/settings/v2/set", () =>
        {
            app.Logger.LogWarning("(API) /api/settings/v2/set STUB");

            return File.ReadAllText("DefaultPlayerSettings.json");
        });

        app.MapPost("/api/images/v4/uploadsaved", async (HttpRequest request) =>
        {
            var file = request.Form.Files.FirstOrDefault();

            string fileName = Guid.NewGuid() + ".jpg";

            using (var stream = new FileStream("wwwroot/" + fileName, FileMode.Create))
            {
                await file.CopyToAsync(stream);
            }

            return Results.Ok(new { ImageName = fileName });
        }).DisableAntiforgery();
    }

    private static bool IsSentinelValue(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        string normalized = value.Trim();

        if (long.TryParse(normalized, out long numeric) && numeric <= 0)
        {
            return true;
        }

        string[] sentinels =
        {
            "0", "-1", "null", "none", "undefined", "unknown", "stub",
            "sentinel", "nometa", "no_meta", "no-meta", "fake", "guest"
        };

        return sentinels.Contains(normalized, StringComparer.OrdinalIgnoreCase);
    }

    private static TokenResponse BuildTokenResponse()
    {
        return new TokenResponse
        {
            access_token = BuildJWTToken(),
            expires_in = 43200,
            key = "FFez0R2bkFhD60xs4h1Vz9IczHop8Y90xGfaQ7wVLGU=",
            refresh_token = "1093F3F27DA152B7EB51E02D12193FE961B89A4D1953B1817FBC0CDEF5E6F47C",
            scope = "offline_access rn",
            token_type = "Bearer"
        };
    }

    private static void AddLoggedInUser(string token, CachedAccount cached, int deviceClass, bool preservePresence)
    {
        BulkAccount account = EnsureAccountFiles(cached.AccountId, cached.PlatformId);

        List<OutfitSaveRequest> outfits = JsonSerializer.Deserialize<List<OutfitSaveRequest>>(
            File.ReadAllText("ServerData/Accounts/" + cached.AccountId + "/Outfits.json")) ?? new();

        List<PlayerSetting> ps = JsonSerializer.Deserialize<List<PlayerSetting>>(
            File.ReadAllText("ServerData/Accounts/" + cached.AccountId + "/PlayerSettings.json")) ?? new();

        lock (UsersLock)
        {
            LoggedInUser? existing = null;

            for (int i = currentUsers.Count - 1; i >= 0; i--)
            {
                if (currentUsers[i].id == cached.AccountId)
                {
                    existing = currentUsers[i];
                    break;
                }
            }

            if (existing != null)
            {
                existing.token = "Bearer " + token;
                existing.account = account;
                existing.outfits = outfits;
                existing.ps = ps;
                existing.deviceClass = deviceClass;

                if (!preservePresence)
                {
                    existing.currentInstance = null;
                    existing.heartbeat = null;
                }

                // Collapse older duplicate sessions for this account so a
                // later token grant can never match a stale presence entry.
                currentUsers.RemoveAll(u => !ReferenceEquals(u, existing) && u.id == cached.AccountId);

                existing.UpdateHeartbeat();
                return;
            }

            LoggedInUser user = new()
            {
                token = "Bearer " + token,
                id = cached.AccountId,
                account = account,
                outfits = outfits,
                ps = ps,
                deviceClass = deviceClass
            };

            currentUsers.Add(user);
            user.UpdateHeartbeat();
        }
    }

    private static void DeduplicateUsers()
    {
        lock (UsersLock)
        {
            if (currentUsers == null || currentUsers.Count < 2)
            {
                return;
            }

            HashSet<int> seen = new();
            List<LoggedInUser> deduplicated = new(currentUsers.Count);

            // Keep the most recently added session for each account (the one a
            // still-running client is actually using) and drop the rest.
            for (int i = currentUsers.Count - 1; i >= 0; i--)
            {
                LoggedInUser user = currentUsers[i];
                if (seen.Add(user.id))
                {
                    deduplicated.Add(user);
                }
            }

            deduplicated.Reverse();
            currentUsers.Clear();
            currentUsers.AddRange(deduplicated);
        }
    }

    private static CachedAccount EnsureCachedAccount(string platformId)
    {
        if (IsSentinelValue(platformId))
        {
            throw new ArgumentException("Sentinel platform identity is not accepted.", nameof(platformId));
        }

        lock (AccountLock)
        {
            Directory.CreateDirectory("ServerData/CachedAccounts");
            Directory.CreateDirectory("ServerData/Accounts");

            string path = "ServerData/CachedAccounts/" + platformId + ".json";

            if (!File.Exists(path))
            {
                int accountId = Directory.GetDirectories("ServerData/Accounts").Length + 1;
                while (Directory.Exists("ServerData/Accounts/" + accountId))
                {
                    accountId++;
                }

                Accounts.CreateAccount(accountId, platformId);

                CachedAccount created = new()
                {
                    AccountId = accountId,
                    LastLoginTime = DateTime.UtcNow,
                    Platform = PlatformType.All,
                    PlatformId = platformId,
                    RequirePassword = false
                };

                File.WriteAllText(path, JsonSerializer.Serialize(created));
                return created;
            }

            CachedAccount cached = JsonSerializer.Deserialize<CachedAccount>(File.ReadAllText(path))
                ?? throw new InvalidOperationException("Cached account file is empty: " + path);

            string accountPlatform = IsSentinelValue(cached.PlatformId ?? string.Empty) ? platformId : cached.PlatformId!;
            EnsureAccountFiles(cached.AccountId, accountPlatform);
            return cached;
        }
    }

    private static BulkAccount EnsureAccountFiles(int accountId, string platformId)
    {
        string dir = "ServerData/Accounts/" + accountId;
        Directory.CreateDirectory(dir);

        string userPath = dir + "/user.json";
        if (!File.Exists(userPath))
        {
            Accounts.CreateAccount(accountId, platformId);
        }

        if (!File.Exists(dir + "/Outfits.json"))
        {
            File.WriteAllText(dir + "/Outfits.json", "[]");
        }

        if (!File.Exists(dir + "/PlayerSettings.json"))
        {
            File.Copy("DefaultPlayerSettings.json", dir + "/PlayerSettings.json");
        }

        if (!File.Exists(dir + "/Avatar.json"))
        {
            File.Copy("DefaultAvatar.json", dir + "/Avatar.json");
        }

        if (!File.Exists(dir + "/avoidjuniors"))
        {
            File.WriteAllText(dir + "/avoidjuniors", "false");
        }

        return JsonSerializer.Deserialize<BulkAccount>(File.ReadAllText(userPath))
            ?? throw new InvalidOperationException("Account file is empty: " + userPath);
    }

    private static string BuildJWTToken()
    {
        var roles = new List<string>
        {
            "influencer",
            "developer",
            "moderator",
            "screenshare",
            "keepsake",
            "livekeepsakeeventroomsaveoverride",
            "multiinstanceevent",
            "betastudio",
            "ugcloc"
        };

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes("SecretKeywqewqeqqqqqqqqqqqweeeeeeeeeeeeeeeeeeeqweqe"));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var issuer = "reccc";

        var claims = new[]
        {
            new Claim("sub", "0"),
            new Claim("role", JsonSerializer.Serialize(roles), JsonClaimValueTypes.JsonArray),
            new Claim(JwtRegisteredClaimNames.Iat, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64)
        };

        var jwtValidity = DateTime.Now.AddDays(30);

        var token = new JwtSecurityToken(issuer,
            claims: claims,
            expires: jwtValidity,
            signingCredentials: creds);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
