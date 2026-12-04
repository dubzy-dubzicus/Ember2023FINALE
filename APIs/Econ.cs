using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;

namespace asdfasdf.APIs;

public static class Econ
{
    private static List<OutfitSaveRequest> outfits;

    // Equipment skins (basketball, Maker Pen, swords, ...) are selected by the
    // client through POST/PUT /api/equipment/v1/update, which only flips the
    // Favorited flag on the matching modification. The unlocked list is served
    // back from /api/equipment/v2/getUnlocked on the next login, so it has to be
    // stored per account instead of re-reading the static seed every time.
    private static readonly object EquipmentLock = new();

    private static string EquipmentPath(int accountId)
    {
        return "ServerData/Accounts/" + accountId + "/Equipment.json";
    }

    private static string EnsureEquipmentFile(int accountId)
    {
        string path = EquipmentPath(accountId);

        if (!File.Exists(path))
        {
            Directory.CreateDirectory("ServerData/Accounts/" + accountId);
            File.Copy("equipment.json", path, overwrite: false);
        }

        return path;
    }

    private static LoggedInUser? UserForRequest(HttpRequest request)
    {
        string auth = request.Headers.Authorization.ToString();

        if (string.IsNullOrEmpty(auth))
        {
            return null;
        }

        foreach (var user in Auth.currentUsers)
        {
            if (user.token == auth)
            {
                return user;
            }
        }

        return null;
    }

    private static string? StringValue(JsonObject obj, string name)
    {
        JsonNode? node = obj[name];

        if (node is not JsonValue value || !value.TryGetValue<string>(out string? text))
        {
            return null;
        }

        return text;
    }

    private static bool BoolValue(JsonObject obj, string name, bool fallback = false)
    {
        JsonNode? node = obj[name];

        if (node is not JsonValue value || !value.TryGetValue<bool>(out bool flag))
        {
            return fallback;
        }

        return flag;
    }
    
    public static void Init(WebApplication app)
    {
        if (!File.Exists("ServerData/Accounts/2/Outfits.json"))
        {
            File.WriteAllText("ServerData/Accounts/2/Outfits.json", "[]");
        }

        outfits = JsonSerializer.Deserialize<List<OutfitSaveRequest>>(File.ReadAllText("ServerData/Accounts/2/Outfits.json"));
        
        app.MapGet("/api/avatar/v1/defaultunlocked", () =>
        {
            return File.ReadAllText("avataritems.json");
        });

        app.MapGet("/api/timeLimitedEvents/cbe9582c-6314-4ba3-ad0e-57d220b79aff", () =>
        {
            app.Logger.LogWarning("(econ) /api/timeLimitedEvents/cbe9582c-6314-4ba3-ad0e-57d220b79aff STUB");
            
            Guid ReplicationId = Guid.NewGuid();

            // TimedEventXpSource xpSource = new();
            // TimedEventXpMultiplier xpMultiplier = new()
            // {
            //     XpMultiplier = 2
            // };
            //
            // TimeLimitedEvent limitedEvent = new()
            // {
            //     TimeLimitedEventId = 0,
            //     ReplicationId = ReplicationId,
            //     Name = "An event",
            //     StartTime = DateTime.UtcNow,
            //     EndTime = DateTime.UtcNow.AddHours(24),
            //     Metadata = "stub",
            //     Config = new()
            //     {
            //         CurrencyGrant = new()
            //         {
            //             TimedCurrencyGrantId = 0
            //         },
            //         XpSinks = [new()
            //         {
            //             XpSources = new(new []{xpSource}),
            //             XpMultipliers = new( new []{xpMultiplier}),
            //             GiftMessage = "A Gift"
            //         }],
            //         TeamConfig = new()
            //         {
            //             TimeLimitedEventTeamConfigId = 0,
            //             TimeLimitedEventTeamConfig = new()
            //             {
            //                 TimeLimitedEventTeamConfigId = 0,
            //                 ReplicationId = ReplicationId,
            //                 MaxPlayersPerTeam = 4,
            //                 TeamRegistrationStartTime = DateTime.UtcNow,
            //                 TeamRegistrationEndTime = DateTime.UtcNow.AddHours(24),
            //                 ActiveExperiment = "experiment"
            //             }
            //         }
            //     }
            // };

            return File.ReadAllText("event_cbe9582c-6314-4ba3-ad0e-57d220b79aff.json");
        });

        app.MapGet("/api/avatar/v4/items", () => File.ReadAllText("avataritems.json"));
        app.MapGet("/api/avatar/v1/defaultbaseavataritems", () => File.ReadAllText("defaultbaseavataritems.json"));

        // Read-only store views. No catalogue exists on this server; return an
        // empty list so the palette Store row renders instead of failing on a
        // 404 and blanking the grid.
        app.MapGet("/api/catalog/v1/all", () => Results.Json(Array.Empty<object>()));
        app.MapGet("/api/ugcPurchasables", () => Results.Json(Array.Empty<object>()));
        app.MapGet("/api/ugcPurchasables/v1/items/bulk", () => Results.Json(Array.Empty<object>()));

        app.MapGet("/api/storefronts/v4/balance/{type}", (int type) =>
        {
            app.Logger.LogWarning("(econ) /api/storefronts/v4/balance/500 STUB");

            List<BalanceResponse> responses = new();
            
            BalanceResponse response = new()
            {
                Balance = 1000,
                CurrencyType = -type,
                BalanceType = StorefrontBalanceType.SteamPurchased
            };
            
            responses.Add(response);
            
            return responses;
        });

        app.MapGet("/api/roomkeys/v1/room", (int roomId) =>
        {
            app.Logger.LogWarning("(econ) /api/roomkeys/v1/room STUB");

            return "[]";
        });

        app.MapGet("/econ/customAvatarItems/v1/owned", (int skip, int take) =>
        {
            app.Logger.LogWarning("(econ) /econ/customAvatarItems/v1/owned STUB");

            OwnedCustomAvatarItems owned = new()
            {
                TotalResults = 0,
                Results = Array.Empty<object>()
            };

            return owned;
        });

        app.MapGet("/api/avatar/v2", (HttpRequest request) =>
        {
            foreach (var user in Auth.currentUsers)
            {
                if (user.token == request.Headers.Authorization[0])
                {
                    return File.ReadAllText("ServerData/Accounts/" + user.id + "/Avatar.json");
                }
            }

            return "{}";
            // return Results.NotFound();
        });

        app.MapGet("/api/objectives/v1/myprogress", () =>
        {
            app.Logger.LogWarning("(econ) /api/objectives/v1/myprogress STUB");

            List<ObjectiveGroup> objectiveGroups = new();
            List<Objective> objectives = new();

            ObjectiveGroup group = new()
            {
                ClearedAt = DateTime.Now.AddYears(1),
                Group = 0,
                IsCompleted = false,
                RequiresCompleteOnServer = false
            };

            Objective objective = new()
            {
                Group = 0,
                HasClaimedReward = false,
                Index = 0,
                IsCompleted = false,
                IsRewarded = false,
                Progress = 0,
                VisualProgress = 0,
            };

            objectiveGroups.Add(group);
            objectives.Add(objective);

            MyProgress myProgress = new()
            {
                ObjectiveGroups = objectiveGroups,
                Objectives = objectives
            };

            return myProgress;
        });

        app.MapPost("/api/objectives/v1/updateobjective", () =>
        {
            app.Logger.LogWarning("(econ) /api/objectives/v1/updateobjective STUB");

            return "";
        });

        app.MapGet("/api/storefronts/v3/giftdropstore/{id}", () =>
        {
            app.Logger.LogWarning("(econ) /api/storefronts/v3/giftdropstore/3 STUB");

            return File.ReadAllText("giftdrop.json");
        });

        app.MapGet("/api/checklist/v1/current", () =>
        {
            app.Logger.LogWarning("(econ) /api/checklist/v1/current STUB");

            List<ChecklistObjective> objectives = new();

            ChecklistObjective objective = new()
            {
                Order = 0,
                Objective = ObjectiveType.AddAFriend,
                Count = 1
            };
            ChecklistObjective objective2 = new()
            {
                Order = 1,
                Objective = ObjectiveType.CheerARoom,
                Count = 5
            };
            
            objectives.Add(objective);
            objectives.Add(objective2);

            return objectives;
        });

        app.MapGet("/api/challenge/v2/getCurrent", () =>
        {
            app.Logger.LogWarning("(econ) /api/challenge/v2/getCurrent STUB");

            return File.ReadAllText("weeklychallenge.json");
        });

        app.MapGet("/api/avatar/v3/saved", (HttpRequest request) =>
        {
            foreach (var user in Auth.currentUsers)
            {
                if (user.token == request.Headers.Authorization[0])
                {
                    return Results.Ok(user.outfits);
                }
            }
            
            return Results.NotFound();
        });

        app.MapPost("/api/avatar/v3/saved/set", ([FromBody] OutfitSaveRequest request, HttpRequest hrequest) =>
        {
            List<OutfitSaveRequest> outfits = null;
            int id = 0;
            
            foreach (var user in Auth.currentUsers)
            {
                if (user.token == hrequest.Headers.Authorization[0])
                {
                    outfits = user.outfits;
                    id = user.id;
                }
            }
            
            if (outfits.Exists(x => x.Slot == request.Slot))
            {
                outfits.Remove(outfits.Find(x => x.Slot == request.Slot));
            }
            
            outfits.Add(request);
            
            File.WriteAllText("ServerData/Accounts/" + id + "/Outfits.json", JsonSerializer.Serialize(outfits));
            
            return Results.Created("/api/avatar/v3/saved/set", request);
        });

        app.MapPost("/api/avatar/v4/saved/set", ([FromBody] OutfitSaveRequest request, HttpRequest hrequest) =>
        {
            List<OutfitSaveRequest> outfits = null;
            int id = 0;
            
            foreach (var user in Auth.currentUsers)
            {
                if (user.token == hrequest.Headers.Authorization[0])
                {
                    outfits = user.outfits;
                    id = user.id;
                }
            }
            
            if (outfits.Exists(x => x.Slot == request.Slot))
            {
                outfits.Remove(outfits.Find(x => x.Slot == request.Slot));
            }
            
            outfits.Add(request);
            
            File.WriteAllText("ServerData/Accounts/" + id + "/Outfits.json", JsonSerializer.Serialize(outfits));

            var response = new
            {
                Success = true,
                Slot = request.Slot
            };
            
            return Results.Created("/api/avatar/v4/saved/set", response);
        });

        app.MapPost("/api/avatar/v2/set", async (HttpRequest request) =>
        {
            var body = new StreamReader(request.Body);
            var requestBody = await body.ReadToEndAsync();
            
            foreach (var user in Auth.currentUsers)
            {
                if (user.token == request.Headers.Authorization[0])
                {
                    await File.WriteAllTextAsync("ServerData/Accounts/" + user.id + "/Avatar.json", requestBody);
                    return Results.Ok();
                }
            }
            
            return Results.NotFound();
        }).DisableAntiforgery();

        app.MapGet("/api/equipment/v2/getUnlocked", (HttpRequest request) =>
        {
            LoggedInUser? user = UserForRequest(request);

            if (user == null)
            {
                // Unauthenticated callers still get the catalogue; logged-in
                // callers get their own copy with saved skin favourites.
                return File.ReadAllText("equipment.json");
            }

            lock (EquipmentLock)
            {
                string path = EnsureEquipmentFile(user.id);
                return File.ReadAllText(path);
            }
        });

        // The client persists tool/equipment skin choices by favouriting the
        // modification (see "Favorite skin set." in the client). Without this
        // route the request 404s and the skin resets on the next launch.
        app.MapMethods("/api/equipment/v1/update", new[] { "POST", "PUT" }, async (HttpRequest request) =>
        {
            LoggedInUser? user = UserForRequest(request);

            if (user == null)
            {
                return Results.Unauthorized();
            }

            string body;

            using (var reader = new StreamReader(request.Body))
            {
                body = await reader.ReadToEndAsync();
            }

            JsonNode? root;

            try
            {
                root = JsonNode.Parse(body);
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { success = false, error = "Invalid request body." });
            }

            JsonArray updates;

            if (root is JsonArray array)
            {
                updates = array;
            }
            else if (root is JsonObject obj)
            {
                JsonArray? wrapped = null;

                // The client normally posts a bare array, but the reference
                // servers also accept a few wrapper shapes. Match the wrapper
                // name without caring about casing so "Items"/"Equipment" work.
                foreach (var property in obj)
                {
                    if (property.Value is not JsonArray candidateArray)
                    {
                        continue;
                    }

                    if (property.Key.Equals("items", StringComparison.OrdinalIgnoreCase) ||
                        property.Key.Equals("equipment", StringComparison.OrdinalIgnoreCase) ||
                        property.Key.Equals("equipments", StringComparison.OrdinalIgnoreCase) ||
                        property.Key.Equals("results", StringComparison.OrdinalIgnoreCase) ||
                        property.Key.Equals("updates", StringComparison.OrdinalIgnoreCase))
                    {
                        wrapped = candidateArray;
                        break;
                    }
                }

                updates = wrapped ?? new JsonArray(obj.DeepClone());
            }
            else
            {
                return Results.BadRequest(new { success = false, error = "Invalid request body." });
            }

            lock (EquipmentLock)
            {
                string path = EnsureEquipmentFile(user.id);
                JsonArray catalogue;

                try
                {
                    catalogue = JsonNode.Parse(File.ReadAllText(path))?.AsArray() ?? new JsonArray();
                }
                catch (JsonException)
                {
                    catalogue = new JsonArray();
                }

                Dictionary<string, JsonObject> byGuid = new(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, JsonObject> byPrefabAndGuid = new(StringComparer.Ordinal);

                foreach (JsonNode? node in catalogue)
                {
                    if (node is not JsonObject item)
                    {
                        continue;
                    }

                    string? guid = StringValue(item, "ModificationGuid");
                    string? prefab = StringValue(item, "PrefabName");

                    if (string.IsNullOrEmpty(guid))
                    {
                        continue;
                    }

                    byGuid[guid] = item;

                    if (!string.IsNullOrEmpty(prefab))
                    {
                        byPrefabAndGuid[prefab + "\n" + guid] = item;
                    }
                }

                int applied = 0;

                foreach (JsonNode? node in updates)
                {
                    if (node is not JsonObject update)
                    {
                        continue;
                    }

                    string? guid = StringValue(update, "ModificationGuid");
                    string? prefab = StringValue(update, "PrefabName");

                    if (string.IsNullOrEmpty(guid))
                    {
                        continue;
                    }

                    JsonObject? item = null;

                    if (!string.IsNullOrEmpty(prefab))
                    {
                        byPrefabAndGuid.TryGetValue(prefab + "\n" + guid, out item);
                    }

                    if (item == null)
                    {
                        byGuid.TryGetValue(guid, out item);
                    }

                    if (item == null)
                    {
                        continue;
                    }

                    item["Favorited"] = BoolValue(update, "Favorited");
                    applied++;
                }

                File.WriteAllText(path, catalogue.ToJsonString());

                app.Logger.LogInformation(
                    $"(econ) /api/equipment/v1/update account={user.id} entries={updates.Count} applied={applied}");

                if (applied != updates.Count)
                {
                    // Most likely an unknown guid or an unexpected body shape.
                    // Keep a short preview so the next client test is easy to
                    // diagnose without dumping the whole equipment list.
                    string preview = body.Length > 400 ? body.Substring(0, 400) : body;
                    app.Logger.LogWarning(
                        $"(econ) equipment update account={user.id} skipped={updates.Count - applied} body={preview}");
                }
            }

            return Results.Ok(new { success = true });
        });

        app.MapGet("/api/consumables/v2/getUnlocked", () =>
        {
            app.Logger.LogWarning("(econ) /api/consumables/v2/getUnlocked STUB");

            return File.ReadAllText("consumables.json");
        });

        app.MapGet("/api/avatar/v2/gifts", () =>
        {
            app.Logger.LogWarning("(econ) /api/avatar/v2/gifts STUB");

            List<GiftRow> rows = new();
            
            GiftRow row = new()
            {
                id = 0,
                data = null,
                created_at = DateTime.Now
            };

            rows.Add(row);
            
            return rows;
        });

        app.MapGet("/api/gamerewards/v1/pending", () =>
        {
            app.Logger.LogWarning("(econ) /api/gamerewards/v1/pending STUB");

            return "[]";
        });

        app.MapGet("/api/roomkeys/v1/mine", () =>
        {
            app.Logger.LogWarning("(econ) /api/roomkeys/v1/mine STUB");

            return "[]";
        });

        app.MapGet("/api/roomcurrencies/v1/currencies", () =>
        {
            app.Logger.LogWarning("(econ) /api/roomcurrencies/v1/currencies STUB");
            
            return "[]";
        });

        app.MapGet("/api/roomcurrencies/v1/getAllBalances", () =>
        {
            app.Logger.LogWarning("(econ) /api/roomcurrencies/v1/getAllBalances STUB");
            
            return "[]";
        });

        app.MapGet("/api/roomconsumables/v1/roomConsumable/room/{roomId}", () =>
        {
            app.Logger.LogWarning("/api/roomconsumables/v1/roomConsumable/room/{{roomId}} STUB");

            return "[]";
        });

        app.MapGet("/api/roomconsumables/v1/roomConsumable/room/{roomId}/me", () =>
        {
            app.Logger.LogWarning("/api/roomconsumables/v1/roomConsumable/room/{{roomId}}/me STUB");

            return "[]";
        });

        app.MapPost("/api/CampusCard/v1/UpdateAndGetSubscription", () =>
        {
            CampusCardSubscription value = new()
            {
                canBuySubscription = true,
                subscription = new()
                {
                    CreatedAt = DateTime.Now,
                    ExpirationDate = DateTime.UtcNow.AddDays(30),
                    IsActive = true,
                    IsAutoRenewing = true,
                    Level = 0,
                    ModifiedAt = DateTime.Now,
                    Period = 0,
                    PlatformId = "0",
                    PlatformPurchaseId = "0",
                    PlatformType = 0,
                    RecNetPlayerId = 0,
                    SubscriptionId = 0
                },
                platformAccountSubscribedPlayerId = 0
            };
            
            return Results.Created("/api/CampusCard/v1/UpdateAndGetSubscription", value);
        });

        app.MapGet("/api/itemWishlists/v1/wishlist/me", () =>
        {
            app.Logger.LogWarning("(econ) /api/itemWishlists/v1/wishlist/me STUB");

            return "[]";
        });

        // app.MapGet("/api/subscriptionseasons/v1/seasons/current", () =>
        // {
        //     app.Logger.LogWarning("(econ) /api/subscriptionseasons/v1/seasons STUB");
        //
        //     return "{}";
        // });

        app.MapPost("/api/consumables/v1/consume", () =>
        {
            app.Logger.LogWarning("(econ) /api/consumables/v1/consume STUB");

            return Results.Ok();
        });

        app.MapPost("/subscription/v1/cancel", () =>
        {
            return Results.Ok();
        });
    }
}