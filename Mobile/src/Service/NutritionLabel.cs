using System.Globalization;
using System.Text.RegularExpressions;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Models;

namespace MomentumGroves.Mobile.Service;

/// <summary>Reads aligned Danish and English label rows without merging alternative columns.</summary>
public static class NutritionLabel
{
    private const string Number = @"(?:\d+\s*[.,]\s*\d+|\d+|[.,]\d+)";
    private const string Portion = @"(?:serving(?:\s+size)?|portion(?:sstørrelse|sstorrelse|\s+size)?|pors)";

    private static readonly Regex Header =
        new(
            $@"\b(?:(?<portion>{Portion})\b[.:=(\s]*(?:(?:1\s*\(\s*)?(?<amount>{Number})\s*(?<unit>ml|g)\b)?|(?:per|pr\.?)?(?<amount>100)\s*(?<unit>ml|g)\b|(?<portion>(?:per|pr\.?)(?!\s*100\s*(?:ml|g)\b)\s*(?<amount>{Number})\s*(?<unit>ml|g)\b))");

    private static readonly Regex Nutrient =
        new(
            @"(?<![a-zæøå])(protein(?:er|s)?|prote[inl1][nl]|prot|kulhydrat(?:er)?|kulh|carbohydrates?|carbs?|fedt|fat|lipids?|kostfibre?|fib(?:er|re)s?|energi|energy|calories|kcal|kj)(?![a-zæøå])");

    private static readonly Regex Reference = new(
        @"reference\s*(?:intake|indtag)|daily value|dagligt reference|gennemsnitlig voksen|average adult|8\s*400\s*kj\s*/?\s*2\s*000\s*kcal|\b(?:ri|gda)\b.*(?:kj|kcal)|^\s*[*†(]*\s*(?:(?:energy|energi|calories)\s*:?\s*)?(?:2\s*000\s*kcal|8\s*400\s*kj)\s*[/)*]*$");

    private static readonly Regex ReferenceColumn = new(@"%|\b(?:ri|gda|dv|referenceindtag|reference intake)\b");

    private static readonly Regex NamedProduct = new(
        @"^(?:(?:product name|produktnavn|varebetegnelse|varenavn)\s*[:\-]?\s+|(?:product|produkt)\s*[:\-]\s*)(.+)$",
        RegexOptions.IgnoreCase);

    private static readonly Regex Excluded =
        new(@"saturat|mætt|maett|sugar|sukker|heraf|of which|trans fat|tilsat|added|polyol");

    private static readonly Regex Measurement =
        new($@"(?<![\d.,])(?<value>{Number})\s*(?<unit>kcal|kj|mg|g|%|cal)?(?![a-z\d.,])");

    private static readonly Regex Percentage = new($@"[<>≤≥~≈]?\s*(?<![\d.,]){Number}\s*%");
    private static readonly Regex ServingSize = new($@"\b(?<amount>{Number})\s*(?<unit>ml|g)\b");
    private static readonly Regex Qualified = new(@"[<>≤≥~≈−]|-\s*\d|less than|under\b|mindre end|trace|spor af");
    private static readonly Regex UnsupportedUnit = new(@"\b(?:ounces?|oz|kg|lb|mcg|µg|cl|dl|litres?|liters?|l)\b");

    /// <summary>Orders OCR words by printed row, then reads each basis independently.</summary>
    /// <param name="words">Words from one upright preview.</param>
    /// <returns>Supported columns, or an empty list when alignment is ambiguous.</returns>
    public static List<LabelColumn> Read(IEnumerable<LabelWord> words)
    {
        var rows = Rows(words);
        var name = ProductName(rows);
        var table = rows.Where(row => !Reference.IsMatch(Line(row)) || Header.IsMatch(Line(row))).ToList();
        var columns = ReadTable(table);
        var standard = columns.FirstOrDefault(column => !column.Serving && column.HasValues);
        return columns.Where(column => column.HasValues ||
                                       standard != null && column.Serving && column.Quantity > 0 &&
                                       column.Unit == standard.Unit)
            .Select(column => column with { ProductName = name }).ToList();
    }

    /// <summary>Uses explicit product labels or a single prominent title above the nutrition panel.</summary>
    /// <param name="rows">Upright rows with original casing.</param>
    /// <returns>A reviewable product name when one candidate stands out.</returns>
    private static string? ProductName(List<List<LabelWord>> rows)
    {
        var titles = new List<string>();
        var body = rows.Where(row => Nutrient.IsMatch(Line(row)) && row.Any(word => word.Text.Any(char.IsDigit)))
            .SelectMany(row => row).ToList();
        if (body.Count == 0)
        {
            return null;
        }

        var height = body.OrderBy(word => word.Height).ElementAt(body.Count / 2).Height;
        foreach (var row in rows)
        {
            var text = string.Join(" ", row.Select(word => word.Text)).Trim();
            var explicitName = NamedProduct.Match(text);
            if (explicitName.Success && explicitName.Groups[1].Value.Any(char.IsLetter))
            {
                return explicitName.Groups[1].Value;
            }

            if (row[0].CenterY < body.Min(word => word.CenterY) && row.Average(word => word.Height) >= height * 1.6 &&
                text.Length is >= 3 and <= 80 && text.All(c => char.IsLetter(c) || " -'&".Contains(c)) &&
                !Regex.IsMatch(Line(row),
                    "nutrition|næring|indhold|deklaration|information|typical|ingredients|portion|serving|average|værdi|facts"))
            {
                titles.Add(text);
            }
        }

        return titles.Count == 1 ? titles[0] : null;
    }

    /// <summary>Resolves table headings before reading nutrient cells.</summary>
    /// <param name="rows">Rows without reference intake footnotes.</param>
    /// <returns>Independently measured columns.</returns>
    private static List<LabelColumn> ReadTable(List<List<LabelWord>> rows)
    {
        var headers = rows.Where(row => Header.IsMatch(Line(row)) && !Nutrient.IsMatch(Line(row)) &&
                                        !Qualified.IsMatch(Line(row))).ToList();
        foreach (var header in headers)
        {
            MarkServingAmount(header);
        }

        AttachWrappedQuantity(rows, headers);
        var paired = headers.Where(row => Header.Matches(Line(row)).Count >= 2).ToList();
        if (paired.Count > 1)
        {
            return [];
        }

        var heading = paired.FirstOrDefault() ??
                      headers.FirstOrDefault(row => !Header.Match(Line(row)).Groups["portion"].Success) ??
                      headers.FirstOrDefault();
        var matches = Header.Matches(heading == null ? "" : Line(heading)).Cast<Match>().ToArray();
        if (matches.Length > 2 || matches.Length == 2 &&
            matches[0].Groups["portion"].Success == matches[1].Groups["portion"].Success)
        {
            return [];
        }

        var data = rows.Where(row => Nutrient.IsMatch(Line(row)) && !Excluded.IsMatch(Line(row)) &&
                                     !Reference.IsMatch(Line(row))).ToList();
        if (heading != null)
        {
            RemoveReferenceColumn(data, heading, matches);
        }

        if (matches.Length < 2)
        {
            return ReadSingle(data, headers, matches.FirstOrDefault());
        }

        var columns = ReadPair(data, heading!, matches);
        ApplyServingSize(columns, headers.Where(row => row != heading));
        return columns;
    }

    /// <summary>Associates a lone quantity directly below a serving heading, ignoring package sizes elsewhere.</summary>
    /// <param name="rows">The complete label in reading order.</param>
    /// <param name="headers">Candidate headings with known horizontal positions.</param>
    private static void AttachWrappedQuantity(List<List<LabelWord>> rows, List<List<LabelWord>> headers)
    {
        foreach (var header in headers)
        {
            var portion = Header.Matches(Line(header)).Cast<Match>()
                .FirstOrDefault(match => match.Groups["portion"].Success && !match.Groups["unit"].Success);
            var next = rows.IndexOf(header) + 1;
            if (portion == null || next >= rows.Count || headers.Contains(rows[next]))
            {
                continue;
            }

            var below = rows[next];
            var text = Line(below).Trim('(', ')', ' ');
            var amount = ServingSize.Match(text);
            if (!amount.Success || amount.Value != text ||
                below[0].CenterY - header[0].CenterY > 2 * header.Max(word => word.Height) ||
                Math.Abs(Anchor(header, portion) - (below[0].Left + below[^1].Right) / 2d) >
                below[^1].Right - below[0].Left)
            {
                continue;
            }

            var word = header.MinBy(item => Math.Abs((item.Left + item.Right) / 2d - Anchor(header, portion)))!;
            var index = header.IndexOf(word);
            header[index] = word with { Text = word.Text + " " + text };
        }
    }

    /// <summary>Identifies a second measured header such as 100 ml | 330 ml.</summary>
    /// <param name="row">A header with a possible second quantity.</param>
    private static void MarkServingAmount(List<LabelWord> row)
    {
        var line = Line(row);
        var sizes = ServingSize.Matches(line).Cast<Match>().ToArray();
        if (sizes.Length != 2 || Header.Matches(line).Count != 1 ||
            sizes.All(size => size.Groups["amount"].Value != "100"))
        {
            return;
        }

        var index = 0;
        for (var i = 0; i < row.Count; i++)
        {
            var word = row[i];
            if (sizes.Any(size => size.Index == index && size.Groups["amount"].Value != "100"))
            {
                row[i] = word with { Text = "per " + word.Text };
                return;
            }

            index += word.Text.Length + 1;
        }
    }

    /// <summary>Discards values under a separate RI heading even if OCR dropped the percent signs.</summary>
    /// <param name="rows">Data rows to trim.</param>
    /// <param name="heading">Printed header.</param>
    /// <param name="matches">Known measurement columns.</param>
    private static void RemoveReferenceColumn(List<List<LabelWord>> rows, List<LabelWord> heading, Match[] matches)
    {
        var anchors = matches.Select(match => Anchor(heading, match)).ToArray();
        foreach (var marker in ReferenceColumn.Matches(Line(heading)).Cast<Match>())
        {
            var reference = Anchor(heading, marker);
            if (anchors.Any(anchor => anchor == reference))
            {
                continue;
            }

            foreach (var row in rows)
            {
                row.RemoveAll(word =>
                {
                    var x = (word.Left + word.Right) / 2d;
                    var amount = word.Text.Any(char.IsDigit) || Qualified.IsMatch(word.Text);
                    return amount && anchors.All(anchor => Math.Abs(x - anchor) > Math.Abs(x - reference));
                });
            }
        }
    }

    /// <summary>Rejects conflicting single-column headings and accepts a separate serving-size declaration.</summary>
    /// <param name="data">Recognized nutrient rows.</param>
    /// <param name="headers">Candidate basis headings.</param>
    /// <param name="basis">The first printed basis, if present.</param>
    /// <returns>One independently measured column or no result when ambiguous.</returns>
    private static List<LabelColumn> ReadSingle(List<List<LabelWord>> data, List<List<LabelWord>> headers, Match? basis)
    {
        var standard = headers.Select(row => Header.Match(Line(row)))
            .Where(match => !match.Groups["portion"].Success).ToList();
        if (standard.Select(match => match.Groups["unit"].Value).Distinct().Count() > 1 ||
            data.Count(HasSeveralColumns) > 1)
        {
            return [];
        }

        basis = standard.FirstOrDefault() ?? basis;
        var columns = new List<LabelColumn> { ReadColumn(data, basis) };
        if (standard.Count > 0 && headers.Any(row => Header.Match(Line(row)).Groups["portion"].Success))
        {
            columns.Add(new LabelColumn(true, null, null, null, null, null, null, null));
        }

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

    /// <summary>Groups words around the running row centre using adjacent word heights.</summary>
    /// <param name="words">Recognized words in any block order.</param>
    /// <returns>Rows in visual reading order.</returns>
    private static List<List<LabelWord>> Rows(IEnumerable<LabelWord> words)
    {
        var rows = new List<List<LabelWord>>();
        foreach (var word in words.OrderBy(word => word.CenterY))
        {
            var first = rows.LastOrDefault()?.LastOrDefault();
            if (first == null || word.CenterY - rows[^1].Average(item => item.CenterY) >
                (word.Height + first.Height) * 0.36)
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
            if (name.Count == 0 && before.Count > 0 && Nutrient.Match(before[0].Text.ToLowerInvariant()) is
                    { Success: true, Index: 0 } key)
            {
                name.Add(before[0] with { Text = key.Value });
            }

            if (HasSeveralColumns(before) || HasSeveralColumns(after) || SplitEnergy(before, after))
            {
                continue;
            }

            first.Add(before);
            second.Add([.. name, .. after]);
        }

        return [ReadColumn(first, matches[0]), ReadColumn(second, matches[1])];
    }

    /// <summary>Rejects a single kJ/kcal pair straddling a column divider.</summary>
    /// <param name="before">Left cell with the shared heading.</param>
    /// <param name="after">Right cell.</param>
    /// <returns>Whether only opposite energy units were found.</returns>
    private static bool SplitEnergy(List<LabelWord> before, List<LabelWord> after)
    {
        var left = Measurements(Line(before));
        var right = Measurements(Line(after));
        return left.Length == 1 && right.Length == 1 && MeasurementKind(left[0]) != MeasurementKind(right[0]) &&
               MeasurementKind(left[0]) != "mass" && MeasurementKind(right[0]) != "mass";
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
        var kcal = fields.TryGetValue("kcal", out var printed)
            ? printed : NutrientValue.Kilocalories(fields.GetValueOrDefault("kj"));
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
        line = Percentage.Replace(line, " ");
        line = Regex.Replace(line, @"(?<=\d)\s*k\s*cal\b", " kcal");
        line = Regex.Replace(line, @"(?<=\d)\s*k\s*j\b", " kj");
        line = Regex.Replace(line, @"\b(\d)\s+(\d{3})\s*(kcal|kj)\b", "$1$2 $3");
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
            _ when name.StartsWith("prot") => "protein",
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
        if (values.Length > 1 && values.Any(value => value.Groups["unit"].Value is not ("kj" or "kcal")))
        {
            return;
        }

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
        if (!fields.TryAdd(key, value) && fields[key] != value)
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
