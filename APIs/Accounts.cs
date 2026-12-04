using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace asdfasdf.APIs;

public static class Accounts
{
    public static BulkAccount account = JsonSerializer.Deserialize<BulkAccount>(File.ReadAllText("ServerData/Accounts/2/user.json"));

    public static void CreateAccount(int accountId, string name)
    {
        if (!Directory.Exists("ServerData/Accounts/" + accountId))
        {
            Directory.CreateDirectory("ServerData/Accounts/" + accountId);
        }
        
        BulkAccount tAccount = new()
        {
            AvailableUsernameChanges = 1,
            Email = "email@email.com",
            Birthday = DateTime.MinValue,
            IsFakeJuniorBirthday = false,
            accountId = accountId,
            username = name,
            displayName = name,
            displayEmoji = "",
            profileImage = "DefaultProfileImage.png",
            bannerImage = "DefaultProfileImage.png",
            isJunior = false,
            platforms = PlatformType.All,
            personalPronouns = PersonalPronouns.None,
            identityFlags = IdentityFlags.None,
            createdAt = DateTime.UtcNow,
            isMetaPlatformBlocked = false
        };
        
        File.WriteAllText("ServerData/Accounts/" + accountId + "/user.json", JsonSerializer.Serialize(tAccount));
        File.WriteAllText("ServerData/Accounts/" + accountId + "/Outfits.json", "[]");
        File.Copy("equipment.json", "ServerData/Accounts/" + accountId + "/Equipment.json");
        File.Copy("DefaultPlayerSettings.json", "ServerData/Accounts/" + accountId + "/PlayerSettings.json");
        File.WriteAllText("ServerData/Accounts/" + accountId + "/avoidjuniors", "false");
        File.Copy("DefaultAvatar.json", "ServerData/Accounts/" + accountId + "/Avatar.json");
    }
    
    public static void Init(WebApplication app)
    {
        app.MapGet("/account/me", (HttpRequest request) =>
        {
            app.Logger.LogInformation(request.Headers.Authorization[0]);

            foreach (var user in Auth.currentUsers)
            {
                if (user.token == request.Headers.Authorization[0])
                {
                    return Results.Ok(user.account);
                }
            }
            
            return Results.NotFound();
        });
        
        app.MapPut("/account/me/displayname", ([FromForm] string displayName, HttpRequest request) =>
        {
            foreach (var user in Auth.currentUsers)
            {
                if (user.token == request.Headers.Authorization[0])
                {
                    user.account.displayName = displayName;
                    File.WriteAllText("ServerData/Accounts/" + user.id + "/user.json", JsonSerializer.Serialize(user.account));

                    ApiResponse response = new()
                    {
                        success = true,
                        error = string.Empty
                    };
                    
                    return Results.Ok(response);
                }
            }
            
            return Results.NotFound();
        }).DisableAntiforgery();

        app.MapPut("/account/me/profileimage", ([FromForm] string imageName, HttpRequest request) =>
        {
            foreach (var user in Auth.currentUsers)
            {
                if (user.token == request.Headers.Authorization[0])
                {
                    user.account.profileImage = imageName;
                    File.WriteAllText("ServerData/Accounts/" + user.id + "/user.json", JsonSerializer.Serialize(user.account));

                    ApiResponse response = new()
                    {
                        success = true,
                        error = string.Empty
                    };
                    
                    return Results.Ok(response);
                }
            }
            
            return Results.NotFound();
        }).DisableAntiforgery();

        app.MapGet("/emojiConfig/whitelistedEmojis", () => Results.Ok(EmojiCatalog.Emojis));
        app.MapGet("/acc/emojiConfig/whitelistedEmojis", () => Results.Ok(EmojiCatalog.Emojis));

        IResult HandleEmoji(
            [FromForm] string? displayEmoji,
            [FromForm] string? emoji,
            [FromForm] string? value,
            HttpRequest request)
        {
            LoggedInUser? user = FindUser(request);
            if (user is null)
            {
                return Results.NotFound();
            }

            string selected = displayEmoji ?? emoji ?? value ?? string.Empty;
            selected = Uri.UnescapeDataString(selected).Trim();

            if (selected.Length > 32 || selected.Any(char.IsControl))
            {
                app.Logger.LogWarning($"(Accounts) rejected emoji for account {user.id}: length={selected.Length}");
                return Results.BadRequest(new
                {
                    success = false,
                    error = "invalid_displayEmoji"
                });
            }

            app.Logger.LogInformation($"(Accounts) /account/me/emoji account={user.id} emoji={selected}");
            user.account.displayEmoji = selected;
            File.WriteAllText("ServerData/Accounts/" + user.id + "/user.json", JsonSerializer.Serialize(user.account));

            return Results.Ok(new ApiResponse
            {
                success = true,
                error = string.Empty,
                value = null
            });
        }

        app.MapPut("/account/me/emoji", HandleEmoji).DisableAntiforgery();
        app.MapPut("/acc/account/me/emoji", HandleEmoji).DisableAntiforgery();

        app.MapPut("/account/me/username", ([FromForm] string username, HttpRequest request) =>
        {
            foreach (var user in Auth.currentUsers)
            {
                if (user.token == request.Headers.Authorization[0])
                {
                    user.account.username = username;
                    File.WriteAllText("ServerData/Accounts/" + user.id + "/user.json", JsonSerializer.Serialize(user.account));

                    ApiResponse response = new()
                    {
                        success = true,
                        error = string.Empty
                    };
                    
                    return Results.Ok(response);
                }
            }
            
            return Results.NotFound();
        }).DisableAntiforgery();

        app.MapGet("/account/bulk", (int id) =>
        {
            List<BulkAccount> accounts = new();
    
            accounts.Add(JsonSerializer.Deserialize<BulkAccount>(File.ReadAllText("ServerData/Accounts/" + id + "/user.json")));
    
            return accounts;
        });

        app.MapGet("/role/developer/{id}", () =>
        {
            return true;
        });

        app.MapGet("/parentalcontrol/me", () =>
        {
            ParentalControl pc = new()
            {
                accountId = account.accountId,
                disallowInAppPurchases = false
            };
    
            return pc;
        });

        app.MapGet("/accountprivacysettings/{id}", () =>
        {
            app.Logger.LogWarning("(Accounts) /accountprivacysettings/{{id}} STUB");

            PrivacySettings privacySettings = new()
            {
                accountId = account.accountId,
                isRecentHistoryVisible = true
            };

            return privacySettings;
        });
    }

    private static LoggedInUser? FindUser(HttpRequest request)
    {
        string token = request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        return Auth.currentUsers.FirstOrDefault(user => user.token == token);
    }
}