using System;

namespace MusorDropHelper;

internal sealed class ScoreRating : IEquatable<ScoreRating>
{
    public string Level { get; set; }
    public double Score { get; set; }
    public string Recommendation { get; set; }
    public string Description { get; set; }

    public ScoreRating(string level, double score, string recommendation, string description)
    {
        Level = level;
        Score = score;
        Recommendation = recommendation;
        Description = description;
    }

    public bool Equals(ScoreRating? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return Level == other.Level && Score.Equals(other.Score) && Recommendation == other.Recommendation && Description == other.Description;
    }

    public override bool Equals(object? obj) => Equals(obj as ScoreRating);

    public override int GetHashCode() => HashCode.Combine(Level, Score, Recommendation, Description);

    public static bool operator ==(ScoreRating? left, ScoreRating? right) => Equals(left, right);
    public static bool operator !=(ScoreRating? left, ScoreRating? right) => !Equals(left, right);
}
