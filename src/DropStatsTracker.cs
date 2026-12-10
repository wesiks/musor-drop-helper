using System;
using System.Collections.Generic;
using System.Linq;

namespace MusorDropHelper;

internal sealed class DropStatsTracker
{
    private const double TrashLimit = 0.5;
    private const double CheapLimit = 2.0;
    private const double MidLimit = 8.0;
    private const double GoodLimit = 25.0;
    private const double FatLimit = 80.0;

    private static readonly HashSet<string> HighRarities = new(StringComparer.Ordinal)
    {
        "rarity_legendary_weapon",
        "rarity_ancient_weapon",
        "rarity_ancient",
        "rarity_legendary",
        "rarity_contraband",
        "rarity_unusual"
    };

    private const int HistoryWindow = 50;
    private const int ShortWindow = 12;

    private readonly LinkedList<DropItem> _history = new();
    private readonly Queue<double> _timestamps = new();

    public int ConsecutiveCheapCount { get; private set; }
    public int ConsecutiveHeatCount { get; private set; }
    public int LastConsecutiveCheapMax { get; private set; }
    public int TotalDropsCount { get; private set; }

    public ScoreRating? CurrentRating { get; private set; }
    private double _smoothedScore = 52.0;

    private static bool IsCheap(DropItem item) => item.PriceUsd < 2.0;

    private static bool IsHeat(DropItem item)
    {
        if (item.IsExpensive || item.PriceUsd >= 8.0)
            return true;

        if (HighRarities.Contains(item.Rarity))
            return true;

        string name = item.Name.ToLowerInvariant();
        if (!name.Contains("knife"))
            return item.Name.Contains('★');

        return true;
    }

    private void RecordDrop(DropItem item)
    {
        _history.AddLast(item);
        while (_history.Count > 800)
        {
            _history.RemoveFirst();
        }

        _timestamps.Enqueue(item.Timestamp);
        while (_timestamps.Count > 50)
        {
            _timestamps.Dequeue();
        }

        TotalDropsCount++;

        if (IsCheap(item) && !IsHeat(item))
        {
            ConsecutiveCheapCount++;
            ConsecutiveHeatCount = 0;
            return;
        }

        if (ConsecutiveHeatCount == 0 && ConsecutiveCheapCount > 0)
        {
            LastConsecutiveCheapMax = ConsecutiveCheapCount;
        }

        ConsecutiveHeatCount = IsHeat(item) ? (ConsecutiveHeatCount + 1) : 0;
        ConsecutiveCheapCount = 0;
    }

    public ScoreRating AddDrop(DropItem item)
    {
        RecordDrop(item);
        CurrentRating = ComputeRating();
        return CurrentRating;
    }

    public ScoreRating AddDrops(IEnumerable<DropItem> items)
    {
        bool hasAny = false;
        foreach (var item in items)
        {
            RecordDrop(item);
            hasAny = true;
        }

        if (!hasAny && CurrentRating != null)
            return CurrentRating;

        CurrentRating = ComputeRating();
        return CurrentRating;
    }

    private List<DropItem> GetLastItems(int count)
    {
        return _history.TakeLast(count).ToList();
    }

    public double GetDropRatePerMinute()
    {
        var list = _timestamps.ToList();
        if (list.Count < 2)
            return 0.0;

        double deltaSeconds = list[^1] - list[0];
        if (deltaSeconds <= 0.0)
            return 0.0;

        return (double)(list.Count - 1) / deltaSeconds * 60.0;
    }

    public Dictionary<string, double> GetWindowStats()
    {
        var list = GetLastItems(HistoryWindow);
        var shortList = GetLastItems(ShortWindow);

        if (list.Count == 0)
        {
            return new Dictionary<string, double>
            {
                ["n"] = 0.0,
                ["avg_price"] = 0.0,
                ["momentum"] = 1.0,
                ["heat_share"] = 0.0,
                ["cheap_share"] = 0.0,
                ["good_share"] = 0.0,
                ["short_heat"] = 0.0,
                ["exp_share"] = 0.0
            };
        }

        int count = list.Count;
        double avgPrice = list.Average(x => x.PriceUsd);
        double shortAvgPrice = shortList.Count > 0 ? shortList.Average(x => x.PriceUsd) : avgPrice;

        return new Dictionary<string, double>
        {
            ["n"] = count,
            ["avg_price"] = avgPrice,
            ["momentum"] = avgPrice > 0.05 ? (shortAvgPrice / avgPrice) : 1.0,
            ["heat_share"] = (double)list.Count(IsHeat) / count,
            ["cheap_share"] = (double)list.Count(x => IsCheap(x) && !IsHeat(x)) / count,
            ["good_share"] = (double)list.Count(x => x.PriceUsd >= 25.0) / count,
            ["short_heat"] = shortList.Count > 0 ? ((double)shortList.Count(IsHeat) / shortList.Count) : 0.0,
            ["exp_share"] = (double)list.Count(x => x.IsExpensive || x.PriceUsd >= 80.0) / count
        };
    }

    public ScoreRating ComputeRating()
    {
        var stats = GetWindowStats();
        if (stats["n"] < 5.0)
        {
            return new ScoreRating("COLD", 48.0, "Мало данных", "Ждём ленту musor.best…");
        }

        double score = 54.0;
        List<string> reasons = [];
        DropItem lastDrop = _history.Last!.Value;
        double momentum = stats["momentum"];

        if (momentum >= 2.0)
        {
            score += 14.0;
            reasons.Add($"spike ×{momentum:0.0}");
        }
        else if (momentum >= 1.45)
        {
            score += 10.0;
            reasons.Add($"рост ×{momentum:0.0}");
        }
        else if (momentum >= 1.15)
        {
            score += 5.0;
        }
        else if (momentum <= 0.7)
        {
            score -= 12.0;
            reasons.Add($"просадка ×{momentum:0.0}");
        }
        else if (momentum <= 0.92)
        {
            score -= 5.0;
        }

        if (stats["heat_share"] >= 0.38)
        {
            score += 12.0;
            reasons.Add($"heat {stats["heat_share"] * 100.0:0}%");
        }
        else if (stats["heat_share"] >= 0.22)
        {
            score += 7.0;
        }
        else if (stats["heat_share"] >= 0.1)
        {
            score += 4.0;
        }
        else if (stats["cheap_share"] >= 0.85)
        {
            score -= 7.0;
            reasons.Add($"суши {stats["cheap_share"] * 100.0:0}%");
        }
        else if (stats["cheap_share"] >= 0.72)
        {
            score -= 4.0;
        }

        if (stats["short_heat"] >= 0.45)
        {
            score += 7.0;
        }
        else if (stats["short_heat"] >= 0.28)
        {
            score += 4.0;
        }

        if (stats["good_share"] >= 0.1)
        {
            score += 7.0;
            reasons.Add($"good+ {stats["good_share"] * 100.0:0}%");
        }

        if (stats["exp_share"] >= 0.05)
        {
            score += 6.0;
            reasons.Add($"expensive {stats["exp_share"] * 100.0:0}%");
        }

        if (LastConsecutiveCheapMax >= 8 && ConsecutiveHeatCount >= 2)
        {
            score += Math.Min(14, 5 + LastConsecutiveCheapMax / 3);
            reasons.Add($"после суши {LastConsecutiveCheapMax}");
        }
        else if (ConsecutiveCheapCount >= 12)
        {
            score -= 5.0;
            reasons.Add($"суши ×{ConsecutiveCheapCount}");
        }

        if (ConsecutiveHeatCount >= 4)
        {
            score += 9.0;
            reasons.Add($"heat×{ConsecutiveHeatCount}");
        }
        else if (ConsecutiveHeatCount >= 3)
        {
            score += 6.0;
        }
        else if (ConsecutiveHeatCount >= 2)
        {
            score += 3.0;
        }

        if (lastDrop.PriceUsd >= 80.0)
        {
            score += 9.0;
            reasons.Add($"FAT ${lastDrop.PriceUsd:0.00}");
        }
        else if (lastDrop.PriceUsd >= 25.0)
        {
            score += 6.0;
        }
        else if (lastDrop.PriceUsd >= 8.0)
        {
            score += 3.0;
        }
        else if (lastDrop.IsExpensive)
        {
            score += 4.0;
        }

        if (stats["avg_price"] >= 8.0)
        {
            score += 5.0;
        }
        else if (stats["avg_price"] >= 3.0)
        {
            score += 2.0;
        }
        else if (stats["avg_price"] < 0.8 && momentum < 1.1)
        {
            score -= 8.0;
            reasons.Add($"avg ${stats["avg_price"]:0.00}");
        }

        if (GetDropRatePerMinute() >= 40.0)
        {
            score += 2.0;
        }

        double clampedScore = Math.Clamp(score, 0.0, 100.0);
        double alpha = clampedScore >= _smoothedScore ? 0.36 : 0.28;
        _smoothedScore = (1.0 - alpha) * _smoothedScore + alpha * clampedScore;
        score = Math.Clamp(_smoothedScore, 0.0, 100.0);

        string level;
        string recommendation;
        string baseDesc;

        if (score >= 80.0)
        {
            level = "FIRE";
            recommendation = "КРУТИТЬ СЕЙЧАС";
            baseDesc = "Окно раздачи: жирные/дорогие скины после суши.";
        }
        else if (score >= 65.0)
        {
            level = "HOT";
            recommendation = "Пора пробовать";
            baseDesc = "Лента разогрелась — decent+ и momentum вверх.";
        }
        else if (score >= 42.0)
        {
            level = "WARM";
            recommendation = "Разогрев";
            baseDesc = "Обычная лента / лёгкий разогрев.";
        }
        else
        {
            level = "COLD";
            recommendation = "Жди / копи";
            baseDesc = "Фаза сбора: лента дешёвая.";
        }

        string fullDesc = baseDesc;
        if (reasons.Count > 0)
        {
            fullDesc = fullDesc + " · " + string.Join("; ", reasons.Take(6));
        }

        return new ScoreRating(level, score, recommendation, fullDesc);
    }

    public IReadOnlyList<DropItem> GetRecentDrops(int count) => GetLastItems(count);
}
