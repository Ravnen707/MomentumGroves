using System.Globalization;
using System.Text.Json;
using MomentumGroves.Core.Models.Achievements;
using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Infrastructure.Serialization;

namespace MomentumGroves.Infrastructure.Repositories.Supabase;

public static class AchievementSourceMapper
{
    /// <summary>Maps a complete, account-gated source response without reading device caches or pending writes.</summary>
    /// <param name="data">The source object from the snapshot RPC.</param>
    /// <returns>Chronological input for shared evaluation.</returns>
    public static AchievementSources Read(JsonElement data)
    {
        var targets = data.GetProperty("targets");
        var source = new AchievementSources
        {
            Foods = data.GetProperty("foods").GetInt32(),
            Recipes = data.GetProperty("recipes").GetInt32(),
            Servings = data.GetProperty("servings").GetInt32(),
            FinalGoal = Number(data.GetProperty("finalGoal")),
            Milestone = ReadMilestone(data.GetProperty("goals")),
            DaysOff = data.GetProperty("daysOff").Deserialize<string[]>(),
            FiberStart = Date(data.GetProperty("fiberStart").GetString()),
            Baseline = targets.TryGetProperty("baseline", out var baseline) ? Target(baseline) : null
        };
        ReadTargets(targets, source);
        ReadFlags(data.GetProperty("sick"), source);
        ReadFlags(data.GetProperty("cheat"), source);
        ReadDiary(data.GetProperty("entries"), source);
        ReadWeights(data.GetProperty("weights"), source);
        ReadSessions(data.GetProperty("done"), source);
        return source;
    }

    /// <summary>Maps dated targets without replacing earlier days with today's profile.</summary>
    /// <param name="targets">Versioned settings history.</param>
    /// <param name="source">Destination observations.</param>
    private static void ReadTargets(JsonElement targets, AchievementSources source)
    {
        foreach (var item in targets.GetProperty("byDate").EnumerateObject())
        {
            if (Date(item.Name) is { } date)
            {
                source.Targets[date] = Target(item.Value);
            }
        }
    }

    /// <summary>Uses the currently enabled manual goal, independently of the final target.</summary>
    /// <param name="goals">Stored goal settings.</param>
    /// <returns>The first valid active manual milestone, if configured.</returns>
    private static double? ReadMilestone(JsonElement goals)
    {
        if (Field(goals, "mode").ToString() != "milestone" || Field(goals, "milestones") is not
            { ValueKind: JsonValueKind.Array } items)
        {
            return null;
        }

        return items.EnumerateArray().Select(Number).FirstOrDefault(value => value is { } kg && WeightProgress.Valid(kg));
    }

    /// <summary>Reads existing weighed records, omitting skipped, estimated or malformed dates.</summary>
    /// <param name="weights">History keyed by local date.</param>
    /// <param name="source">Destination observations.</param>
    private static void ReadWeights(JsonElement weights, AchievementSources source)
    {
        foreach (var item in weights.EnumerateObject())
        {
            if (Date(item.Name) is { } date && Field(item.Value, "status").ToString() == "weighed" &&
                Number(Field(item.Value, "weight")) is { } kg)
            {
                source.Weights[date] = kg;
            }
        }
    }

    /// <summary>Reads the same truthy date and programme keys as the weekly training RPC.</summary>
    /// <param name="done">Current completion flags, excluding deleted sessions.</param>
    /// <param name="source">Destination observations.</param>
    private static void ReadSessions(JsonElement done, AchievementSources source)
    {
        foreach (var item in done.EnumerateObject())
        {
            if (item.Name.Length > 11 && item.Name[10] == ':' && Date(item.Name[..10]) is { } date &&
                Completed(item.Value))
            {
                source.Sessions.Add((date, item.Name[11..]));
            }
        }
    }

    /// <summary>Reads an optional field from legacy entries and missing goal documents.</summary>
    /// <param name="item">Possible source object.</param>
    /// <param name="name">Source key.</param>
    /// <returns>The stored field or an undefined element.</returns>
    private static JsonElement Field(JsonElement item, string name)
    {
        return item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) ? value : default;
    }

    /// <summary>Interprets saved completion flags using the training RPC's exclusions.</summary>
    /// <param name="flag">The programme completion value.</param>
    /// <returns>Whether the value represents completion.</returns>
    private static bool Completed(JsonElement flag)
    {
        return flag.ValueKind switch
        {
            JsonValueKind.False or JsonValueKind.Null => false,
            JsonValueKind.String => flag.GetString() != "",
            JsonValueKind.Number => flag.GetDouble() != 0,
            _ => true
        };
    }

    /// <summary>Collects dates explicitly marked sick or cheat.</summary>
    /// <param name="flags">Stored flag map.</param>
    /// <param name="source">Destination exclusion set.</param>
    private static void ReadFlags(JsonElement flags, AchievementSources source)
    {
        foreach (var item in flags.EnumerateObject())
        {
            if (item.Value.ValueKind == JsonValueKind.True && Date(item.Name) is { } date)
            {
                source.Paused.Add(date);
            }
        }
    }

    /// <summary>Preserves the diary's original order and missing fibre measurements.</summary>
    /// <param name="entries">Dated intake totals.</param>
    /// <param name="source">Destination observations.</param>
    private static void ReadDiary(JsonElement entries, AchievementSources source)
    {
        foreach (var item in entries.EnumerateArray())
        {
            if (Date(item.GetProperty("date").GetString()) is not { } date)
            {
                continue;
            }

            if (!source.Intake.TryGetValue(date, out var day))
            {
                source.Intake[date] = day = [];
            }

            var nutrients = new Nutrients(Number(item.GetProperty("kcal")), Number(item.GetProperty("protein")),
                Number(item.GetProperty("carbs")), Number(item.GetProperty("fat")), Number(item.GetProperty("fiber")));
            day.Add((item.GetProperty("type").GetString() == "drink", nutrients));
        }
    }

    /// <summary>Decodes a stored nutrition target without recalculating it from the current profile.</summary>
    /// <param name="item">Effective or baseline snapshot.</param>
    /// <returns>The complete snapshot, or null when absent.</returns>
    private static NutritionTarget? Target(JsonElement item)
    {
        var target = item.Deserialize<NutritionTarget>(SupabaseJson.Options);
        return target is { Profile: not null, Goals: not null } ? target : null;
    }

    /// <summary>Accepts finite legacy textual or numeric measurements.</summary>
    /// <param name="value">Stored observation.</param>
    /// <returns>A finite value or null.</returns>
    private static double? Number(JsonElement value)
    {
        return double.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
               double.IsFinite(number) ? number : null;
    }

    /// <summary>Parses an exact local day without time zone conversion.</summary>
    /// <param name="key">Stored calendar key.</param>
    /// <returns>A valid calendar date or null.</returns>
    private static DateOnly? Date(string? key)
    {
        return DateOnly.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day : null;
    }
}
