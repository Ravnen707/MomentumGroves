using System.Globalization;
using System.Text.RegularExpressions;
using MomentumGroves.Mobile.Models;

namespace MomentumGroves.Mobile.Service;

/// <summary>Reads aligned Danish and English label rows without merging alternative columns.</summary>
public static class NutritionLabel
{
    private const string Number = @"\d+(?:[.,]\s*\d+)?";
    private const string Portion = @"(?:serving(?:\s+size)?|portion(?:sstørrelse|sstorrelse|\s+size)?|pors)";

    private static readonly Regex Header =
        new(
            $@"\b(?:(?<portion>{Portion})\b[.:=(\s]*(?:(?:1\s*\(\s*)?(?<amount>{Number})\s*(?<unit>ml|g)\b)?|(?<amount>100)\s*(?<unit>ml|g)\b)");

    private static readonly Regex Nutrient =
        new(
            @"(?<![a-zæøå])(proteins?|prot|kulhydrat(?:er)?|kulh|carbohydrates?|carbs?|fedt|fat|lipids?|kostfibre?|fib(?:er|re)s?|energi|energy|calories|kcal|kj)\b");

    private static readonly Regex Excluded =
        new(@"saturat|mætt|maett|sugar|sukker|heraf|of which|trans fat|tilsat|added|polyol");

    private static readonly Regex Measurement =
        new($@"(?<![\d.,])(?<value>{Number})\s*(?<unit>kcal|kj|mg|g|%|cal)?(?![a-z\d.,])");

    private static readonly Regex ServingSize = new($@"\b(?<amount>{Number})\s*(?<unit>ml|g)\b");
    private static readonly Regex Qualified = new(@"[<>≤≥~≈−]|-\s*\d|less than|under\b|mindre end|trace|spor af");
    private static readonly Regex UnsupportedUnit = new(@"\b(?:ounces?|oz|kg|lb|mcg|µg|cl|dl|litres?|liters?|l)\b");

    /// <summary>Orders OCR words by printed row, then reads each basis independently.</summary>
    /// <param name="words">Words from one upright preview.</param>
    /// <returns>Supported columns, or an empty list when alignment is ambiguous.</returns>
    public static List<LabelColumn> Read(IEnumerable<LabelWord> words)
    {
        var rows = Rows(words);
        var headers = rows.Where(row => Header.IsMatch(Line(row)) && !Nutrient.IsMatch(Line(row))).ToList();
        var paired = headers.Where(row => Header.Matches(Line(row)).Count >= 2).ToList();
        if (paired.Count > 1)
        {
            return [];
        }

        var heading = paired.FirstOrDefault() ?? headers.FirstOrDefault();
        var matches = Header.Matches(heading == null ? "" : Line(heading)).Cast<Match>().ToArray();
        if (matches.Length > 2 || matches.Length == 2 &&
            matches[0].Groups["portion"].Success == matches[1].Groups["portion"].Success)
        {
            return [];
        }

        var data = rows.Where(row => Nutrient.IsMatch(Line(row)) && !Excluded.IsMatch(Line(row))).ToList();
        if (matches.Length < 2)
        {
            return ReadSingle(data, headers, matches.FirstOrDefault());
        }

        var columns = ReadPair(data, heading!, matches);
        ApplyServingSize(columns, headers.Where(row => row != heading));
        return columns;
    }

    /// <summary>Rejects conflicting single-column headings and accepts a separate serving-size declaration.</summary>
    /// <param name="data">Recognized nutrient rows.</param>
    /// <param name="headers">Candidate basis headings.</param>
    /// <param name="basis">The first printed basis, if present.</param>
    /// <returns>One independently measured column or no result when ambiguous.</returns>
    private static List<LabelColumn> ReadSingle(List<List<LabelWord>> data, List<List<LabelWord>> headers, Match? basis)
    {
        if (data.Any(HasSeveralColumns) ||
            headers.Count > 1 && headers.Any(row => !Header.Match(Line(row)).Groups["portion"].Success))
        {
            return [];
        }

        var columns = new List<LabelColumn> { ReadColumn(data, basis) };
        ApplyServingSize(columns, headers);
        return columns;
    }

    /// <summary>Uses a separate serving-size line only when it gives one consistent quantity.</summary>
    /// <param name="columns">The paired label columns.</param>
    /// <param name="headers">Other header rows in the frame.</param>
    private static void ApplyServingSize(List<LabelColumn> columns, IEnumerable<List<LabelWord>> headers)
    {
        var index = columns.FindIndex(column => column.Serving);
        if (index < 0)
        {
            return;
        }

        var column = columns[index];
        var sizes = headers.Select(Line)
            .Where(line => Header.Match(line).Groups["portion"].Success && !Qualified.IsMatch(line))
            .SelectMany(line => ServingSize.Matches(line).Cast<Match>())
            .Select(match => (Quantity: Parse(match.Groups["amount"].Value), Unit: (string?)match.Groups["unit"].Value))
            .Append((column.Quantity, column.Unit)).Where(size => size.Quantity > 0).Distinct().ToList();
        if (sizes.Count > 0)
        {
            columns[index] = sizes.Count == 1
                ? column with { Quantity = sizes[0].Quantity, Unit = sizes[0].Unit }
                : column with { Quantity = null, Unit = null };
        }
    }

    /// <summary>Groups words by vertical centre using the smaller word height as a scale.</summary>
    /// <param name="words">Recognized words in any block order.</param>
    /// <returns>Rows in visual reading order.</returns>
    private static List<List<LabelWord>> Rows(IEnumerable<LabelWord> words)
    {
        var rows = new List<List<LabelWord>>();
        foreach (var word in words.OrderBy(word => word.CenterY))
        {
            var first = rows.LastOrDefault()?.FirstOrDefault();
            if (first == null || word.CenterY - first.CenterY > Math.Min(word.Height, first.Height) * 0.65)
            {
                rows.Add([]);
            }

            rows[^1].Add(word);
        }

        foreach (var row in rows)
        {
            row.Sort((left, right) => left.Left.CompareTo(right.Left));
        }

        return rows;
    }

    /// <summary>Reconstructs the printed line for matching.</summary>
    /// <param name="row">Words in horizontal order.</param>
    /// <returns>Lowercase text with one space between words.</returns>
    private static string Line(IEnumerable<LabelWord> row)
    {
        return string.Join(" ", row.Select(word => word.Text)).ToLowerInvariant();
    }

    /// <summary>Finds the centre of a header in preview pixels.</summary>
    /// <param name="row">The heading words.</param>
    /// <param name="match">The printed basis.</param>
    /// <returns>The horizontal anchor for this basis.</returns>
    private static double Anchor(List<LabelWord> row, Match match)
    {
        var offset = 0;
        var left = row[0].Left;
        foreach (var word in row)
        {
            if (offset <= match.Index)
            {
                left = word.Left;
            }

            offset += word.Text.Length + 1;
            if (offset >= match.Index + match.Length)
            {
                return (left + word.Right) / 2d;
            }
        }

        return left;
    }

    /// <summary>Partitions each row at the midpoint between headings, keeping its common nutrient name.</summary>
    /// <param name="rows">Nutrient rows.</param>
    /// <param name="heading">The two-column heading.</param>
    /// <param name="matches">Left and right bases in printed order.</param>
    /// <returns>Two independent columns or no result for overlapping headings.</returns>
    private static List<LabelColumn> ReadPair(List<List<LabelWord>> rows, List<LabelWord> heading, Match[] matches)
    {
        var left = Anchor(heading, matches[0]);
        var right = Anchor(heading, matches[1]);
        if (right <= left)
        {
            return [];
        }

        var divider = (left + right) / 2;
        var first = new List<List<LabelWord>>();
        var second = new List<List<LabelWord>>();
        foreach (var row in rows)
        {
            var before = row.Where(word => (word.Left + word.Right) / 2d < divider).ToList();
            var after = row.Skip(before.Count).ToList();
            var name = before.TakeWhile(word => !word.Text.Any(char.IsDigit) && !Qualified.IsMatch(word.Text)).ToList();
            if (!Aligned(before, after))
            {
                continue;
            }

            first.Add(before);
            second.Add([.. name, .. after]);
        }

        return [ReadColumn(first, matches[0]), ReadColumn(second, matches[1])];
    }

    /// <summary>Rejects split energy pairs, missing cells and extra columns instead of shifting values.</summary>
    /// <param name="left">Words in the left cell including the heading.</param>
    /// <param name="right">Words in the right cell.</param>
    /// <returns>Whether both sides contain the same measurement types.</returns>
    private static bool Aligned(List<LabelWord> left, List<LabelWord> right)
    {
        if (HasSeveralColumns(left) || HasSeveralColumns(right))
        {
            return false;
        }

        var first = Measurements(Line(left));
        var second = Measurements(Line(right));
        return first.Length > 0 && first.Select(MeasurementKind).SequenceEqual(second.Select(MeasurementKind));
    }

    /// <summary>Groups mass measurements while distinguishing the two energy units.</summary>
    /// <param name="value">One recognized amount.</param>
    /// <returns>The unit group used to validate column boundaries.</returns>
    private static string MeasurementKind(Match value)
    {
        var unit = value.Groups["unit"].Value;
        return unit is "kcal" or "kj" ? unit : "mass";
    }

    /// <summary>Rejects repeated values without a usable column boundary.</summary>
    /// <param name="row">A single nutrient row.</param>
    /// <returns>Whether multiple amounts compete for one measurement.</returns>
    private static bool HasSeveralColumns(List<LabelWord> row)
    {
        var values = Measurements(Line(row));
        return values.GroupBy(MeasurementKind).Any(group => group.Count() > 1);
    }

    /// <summary>Associates unique values with one basis. Duplicate readings stay unknown.</summary>
    /// <param name="rows">Rows belonging to this column only.</param>
    /// <param name="basis">The recognized basis, if present.</param>
    /// <returns>Printed amounts before normalization.</returns>
    private static LabelColumn ReadColumn(List<List<LabelWord>> rows, Match? basis)
    {
        var fields = new Dictionary<string, double?>();
        foreach (var row in rows)
        {
            ReadRow(Line(row), fields);
        }

        var quantity = Parse(basis?.Groups["amount"].Value);
        var unit = basis?.Groups["unit"].Value;
        var kcal = fields.TryGetValue("kcal", out var printed) ? printed : fields.GetValueOrDefault("kj") / 4.184;
        return new LabelColumn(basis?.Groups["portion"].Success == true, quantity,
            string.IsNullOrEmpty(unit) ? null : unit,
            kcal, fields.GetValueOrDefault("protein"), fields.GetValueOrDefault("carbs"),
            fields.GetValueOrDefault("fat"), fields.GetValueOrDefault("fibre"));
    }

    /// <summary>Excludes reference intake percentages from nutrient measurements.</summary>
    /// <param name="line">A single printed row.</param>
    /// <returns>Absolute measurements.</returns>
    private static Match[] Measurements(string line)
    {
        return Measurement.Matches(line).Cast<Match>().Where(match => match.Groups["unit"].Value != "%").ToArray();
    }

    /// <summary>Separates energy units from primary gram amounts and ignores qualified values.</summary>
    /// <param name="line">The column's text including its row name.</param>
    /// <param name="fields">Unique readings for the column.</param>
    private static void ReadRow(string line, Dictionary<string, double?> fields)
    {
        var name = Nutrient.Match(line).Value;
        if (name.Length == 0 || Qualified.IsMatch(line) || UnsupportedUnit.IsMatch(line) ||
            Header.IsMatch(line) && line.Contains("per "))
        {
            return;
        }

        var values = Measurements(line);
        if (name is "energi" or "energy" or "calories" or "kcal" or "kj")
        {
            ReadEnergy(name, values, fields);
            return;
        }

        if (values.Length != 1 || values[0].Groups["unit"].Value is not ("g" or "mg" or ""))
        {
            return;
        }

        var key = name switch
        {
            "fedt" or "fat" or "lipid" or "lipids" => "fat",
            "prot" or "protein" or "proteins" => "protein",
            _ when name.StartsWith("fib") || name.StartsWith("kost") => "fibre",
            _ => "carbs"
        };
        var amount = Parse(values[0].Groups["value"].Value);
        Store(fields, key, values[0].Groups["unit"].Value == "mg" ? amount / 1000 : amount);
    }

    /// <summary>Reads explicitly identified energy values and common unit-only row headings.</summary>
    /// <param name="name">The energy heading.</param>
    /// <param name="values">Recognized energy amounts.</param>
    /// <param name="fields">The column being populated.</param>
    private static void ReadEnergy(string name, Match[] values, Dictionary<string, double?> fields)
    {
        foreach (var value in values)
        {
            var unit = value.Groups["unit"].Value;
            if (unit == "" && values.Length == 1)
            {
                unit = name == "calories" ? "kcal" : name;
            }

            if (unit is "kj" or "kcal")
            {
                Store(fields, unit, Parse(value.Groups["value"].Value));
            }
        }
    }

    /// <summary>Marks repeated fields as ambiguous instead of picking an arbitrary row.</summary>
    /// <param name="fields">Readings in this column.</param>
    /// <param name="key">The nutrient or energy unit.</param>
    /// <param name="value">Recognized amount.</param>
    private static void Store(Dictionary<string, double?> fields, string key, double? value)
    {
        if (!fields.TryAdd(key, value))
        {
            fields[key] = null;
        }
    }

    /// <summary>Reads decimal points and commas without interpreting thousands separators.</summary>
    /// <param name="text">A printed number.</param>
    /// <returns>The amount or null for missing or invalid text.</returns>
    private static double? Parse(string? text)
    {
        var normalized = text?.Replace(" ", "").Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
            out var value) && double.IsFinite(value)
            ? value
            : null;
    }
}