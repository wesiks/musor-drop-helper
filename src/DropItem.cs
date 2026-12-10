using System;
using System.Text.Json;

namespace MusorDropHelper;

internal sealed class DropItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public double PriceUsd { get; set; }
    public string ImageUrl { get; set; } = "";
    public string Rarity { get; set; } = "";
    public bool IsExpensive { get; set; }
    public bool IsStatTrak { get; set; }
    public double PriceRub { get; set; }
    public double Timestamp { get; set; }

    public static DropItem FromJson(JsonElement element)
    {
        double priceUsd = (element.TryGetProperty("price_usd", out var pUsd) ? pUsd.GetDouble() : 0.0) / 100.0;
        string name = element.TryGetProperty("market_name", out var mName) ? (mName.GetString() ?? "") : "";

        if (element.TryGetProperty("name", out var nameObj) && nameObj.ValueKind == JsonValueKind.Object)
        {
            if (nameObj.TryGetProperty("ru", out var ruVal) && ruVal.GetString() is { Length: > 0 } ruStr)
            {
                name = ruStr;
            }
            else if (nameObj.TryGetProperty("en", out var enVal) && enVal.GetString() is { Length: > 0 } enStr)
            {
                name = enStr;
            }
        }

        string id = element.TryGetProperty("uuid", out var uuid) ? (uuid.GetString() ?? "") :
                   (element.TryGetProperty("unique_id", out var uid) ? (uid.GetString() ?? "") : "");

        return new DropItem
        {
            Id = id,
            Name = name,
            PriceUsd = priceUsd,
            ImageUrl = element.TryGetProperty("image_url", out var img) ? (img.GetString() ?? "") : "",
            Rarity = element.TryGetProperty("rarity", out var rar) ? (rar.GetString() ?? "") : "",
            IsExpensive = ParseBool(element, "is_expensive"),
            IsStatTrak = ParseBool(element, "is_stattrak"),
            PriceRub = (element.TryGetProperty("price_rub", out var pRub) ? pRub.GetDouble() : 0.0) / 100.0,
            Timestamp = (double)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0
        };
    }

    private static bool ParseBool(JsonElement element, string propName)
    {
        if (!element.TryGetProperty(propName, out var val))
            return false;

        return val.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.Number => val.TryGetInt32(out int iVal) ? iVal != 0 : val.GetDouble() != 0.0,
            JsonValueKind.String => val.GetString() is "1" or "true" or "True",
            _ => false
        };
    }
}
