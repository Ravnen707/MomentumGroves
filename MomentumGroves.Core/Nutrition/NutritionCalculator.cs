using MomentumGroves.Core.Models.Nutrition;

namespace MomentumGroves.Core.Nutrition;

public static class NutritionCalculator
{
    /// <summary>Checks an explicitly supplied body-fat percentage.</summary>
    /// <param name="percent">Body fat as a percentage.</param>
    /// <returns>Whether the value is within the supported range.</returns>
    public static bool ValidBodyFat(double percent)
    {
        return InRange(percent, 0.1, 99.9);
    }

    private static readonly Nutrients UnknownNutrients = new(null, null, null, null, null);

    /// <summary>
    /// Calculates the web calculator's targets and optional statistics from validated inputs.
    /// </summary>
    /// <param name="profile">The calculator inputs.</param>
    /// <returns>The targets, energy statistics and macro shares.</returns>
    /// <exception cref="ArgumentException">The profile or resulting goals are outside the allowed ranges.</exception>
    public static NutritionCalculation Calculate(NutritionProfile profile)
    {
        ValidateProfile(profile);
        var maintenance = Round(BasalMetabolicRate(profile) * ActivityFactor(profile));
        var goals = CalculateGoals(profile, maintenance - profile.Deficit);
        return Describe(new(profile, goals));
    }

    /// <summary>Checks the personal measurements and nutrition settings before calculating goals.</summary>
    /// <param name="profile">The calculator inputs.</param>
    /// <exception cref="ArgumentException">A profile value is invalid.</exception>
    private static void ValidateProfile(NutritionProfile profile)
    {
        if (!HasValidMeasurements(profile) || !HasValidGoalSettings(profile))
        {
            throw new ArgumentException("Check the calculator inputs and their allowed ranges.");
        }
    }

    /// <summary>Checks the inputs used to estimate metabolism and body composition.</summary>
    /// <param name="profile">The calculator inputs.</param>
    /// <returns>Whether all supplied measurements and demographic values are supported.</returns>
    private static bool HasValidMeasurements(NutritionProfile profile)
    {
        return InRange(profile.Weight, 20, 500) && InRange(profile.Height, 100, 250) &&
               profile.Age is >= 18 and <= 110 && profile.Sex is "male" or "female" &&
               (profile.BodyFatPercent is not double bodyFat || ValidBodyFat(bodyFat));
    }

    /// <summary>Checks the training schedule and inputs used to set daily targets.</summary>
    /// <param name="profile">The calculator inputs.</param>
    /// <returns>Whether the schedule and goal settings are within the calculator's limits.</returns>
    private static bool HasValidGoalSettings(NutritionProfile profile)
    {
        return InRange(profile.TargetWeight, 20, 500) && profile.TrainingDays is >= 0 and <= 7 &&
               double.IsFinite(profile.Deficit) && profile.Deficit >= 0 &&
               InRange(profile.ProteinFactor, 0.8, 2.5) && InRange(profile.FatPercent, 15, 45);
    }

    /// <summary>Allocates daily calories to protein and fat, then assigns the remainder to carbohydrates.</summary>
    /// <param name="profile">The validated profile.</param>
    /// <param name="kcal">Daily energy after subtracting the deficit.</param>
    /// <returns>The daily nutrient goals.</returns>
    /// <exception cref="ArgumentException">The calorie or carbohydrate target is too low.</exception>
    private static Nutrients CalculateGoals(NutritionProfile profile, double kcal)
    {
        var protein = Round(profile.TargetWeight * profile.ProteinFactor);
        var fat = Round(kcal * profile.FatPercent / 100 / 9);
        var carbs = Round((kcal - protein * 4 - fat * 9) / 4);
        if (kcal < 1200 || carbs < 0)
        {
            throw new ArgumentException("The target must have at least 1,200 kcal and nonnegative carbohydrates.");
        }

        return new(kcal, protein, carbs, fat, 30);
    }

    /// <summary>Computes display statistics using the target's saved profile and goals.</summary>
    /// <param name="target">The applicable target snapshot.</param>
    /// <returns>The target and its derived statistics.</returns>
    public static NutritionCalculation Describe(NutritionTarget target)
    {
        var profile = target.Profile;
        var rawBmr = BasalMetabolicRate(profile);
        var maintenance = Round(rawBmr * ActivityFactor(profile));
        var loss = EstimateWeeklyLoss(profile, target.Goals, maintenance);
        double? bmi = profile.IncludeBmi ? BodyMassIndex(profile.Weight, profile.Height) : null;
        return new(target, Round(rawBmr), maintenance, loss, bmi, BmiCategory(bmi), MacroShares(target.Goals));
    }

    /// <summary>Calculates each macronutrient's percentage of total macronutrient energy.</summary>
    /// <param name="goals">Daily goals with any missing amounts treated as zero.</param>
    /// <returns>Rounded percentages in protein, carbohydrate and fat order.</returns>
    private static double[] MacroShares(Nutrients goals)
    {
        var macroEnergy = new[] { (goals.Protein ?? 0) * 4, (goals.Carbs ?? 0) * 4, (goals.Fat ?? 0) * 9 };
        var total = macroEnergy.Sum();
        return macroEnergy.Select(energy => total > 0 ? Round(100 * energy / total) : 0).ToArray();
    }

    /// <summary>Classifies an adult's unrounded body mass index.</summary>
    /// <param name="bmi">The optional body mass index.</param>
    /// <returns>The weight category, or null when BMI is omitted.</returns>
    public static string? BmiCategory(double? bmi)
    {
        return bmi switch
        {
            null => null,
            < 18.5 => "Underweight",
            < 25 => "Healthy weight",
            < 30 => "Overweight",
            < 35 => "Obesity class I",
            < 40 => "Obesity class II",
            _ => "Obesity class III"
        };
    }

    /// <summary>Estimates weekly weight loss from body composition and the daily energy deficit.</summary>
    /// <param name="profile">The saved weight and body fat measurements.</param>
    /// <param name="goals">The saved daily nutrient goals.</param>
    /// <param name="maintenance">Daily maintenance energy in kilocalories.</param>
    /// <returns>Estimated kilograms lost per week, or null when required inputs are unavailable.</returns>
    private static double? EstimateWeeklyLoss(NutritionProfile profile, Nutrients goals, double maintenance)
    {
        if (profile.BodyFatPercent is not double percent || !ValidBodyFat(percent) ||
            goals.Kcal is not double kcal)
        {
            return null;
        }

        var fatMass = profile.Weight * percent / 100;
        var fatShare = fatMass / (fatMass + 10.4);
        return (maintenance - kcal) * 7 * 0.004184 / (fatShare * 39.5 + (1 - fatShare) * 7.6);
    }

    /// <summary>
    /// Computes the unrounded Mifflin–St Jeor basal metabolic rate.
    /// </summary>
    /// <param name="profile">The calculator profile.</param>
    /// <returns>Estimated basal energy expenditure in kcal per day.</returns>
    private static double BasalMetabolicRate(NutritionProfile profile)
    {
        return 10 * profile.Weight + 6.25 * profile.Height - 5 * profile.Age + (profile.Sex == "male" ? 5 : -161);
    }

    /// <summary>
    /// Computes the maintenance multiplier for the selected training schedule.
    /// </summary>
    /// <param name="profile">The calculator profile.</param>
    /// <returns>The sedentary factor including any enabled training adjustment.</returns>
    public static double ActivityFactor(NutritionProfile profile)
    {
        return 1.2 + (profile.IncludeTraining ? profile.TrainingDays * 0.05 : 0);
    }

    /// <summary>
    /// Computes unrounded adult body mass index from weight and height.
    /// </summary>
    /// <param name="weight">Weight in kilograms.</param>
    /// <param name="height">Height in centimetres.</param>
    /// <returns>Body mass index in kilograms per square metre.</returns>
    public static double BodyMassIndex(double weight, double height)
    {
        return weight / Math.Pow(height / 100, 2);
    }

    /// <summary>
    /// Builds the dynamic bands for a confirmed day or a local calculator preview.
    /// </summary>
    /// <param name="target">The applicable target snapshot.</param>
    /// <param name="actual">The consumed totals, or null for a calculator preview.</param>
    /// <param name="paused">Whether assessment is paused for a sick day.</param>
    /// <param name="assessFiber">Whether fibre tracking is active and the diary is complete.</param>
    /// <returns>The five metric bands with optional assessments.</returns>
    public static IReadOnlyList<NutrientBand> Bands(NutritionTarget? target, Nutrients? actual, bool paused = false,
        bool assessFiber = true)
    {
        return BandsForGoals(target?.Profile.TargetWeight, target?.Goals, actual, paused, assessFiber);
    }

    /// <summary>
    /// Builds nutrient bands from saved goals and the corresponding planning weight.
    /// </summary>
    /// <param name="targetWeight">The target weight in kilograms, when available.</param>
    /// <param name="goals">The saved nutrient goals.</param>
    /// <param name="actual">The consumed totals, or null for a preview.</param>
    /// <param name="paused">Whether assessment is paused for a sick day.</param>
    /// <param name="assessFiber">Whether fibre tracking is active and the diary is complete.</param>
    /// <returns>The five metric bands with optional assessments.</returns>
    public static IReadOnlyList<NutrientBand> BandsForGoals(double? targetWeight, Nutrients? goals,
        Nutrients? actual = null, bool paused = false, bool assessFiber = true)
    {
        goals ??= UnknownNutrients;
        actual ??= UnknownNutrients;
        var energy = goals.Kcal;
        var proteinFloor = ProteinFloor(targetWeight, goals.Protein);
        return
        [
            Band("Calories", actual.Kcal, energy, .05, paused),
            Band("Protein", actual.Protein, goals.Protein, .10, paused, (energy * .10 / 4, energy * .20 / 4),
                proteinFloor),
            Band("Carbohydrates", actual.Carbs, goals.Carbs, .10, paused, (energy * .45 / 4, energy * .60 / 4)),
            Band("Fat", actual.Fat, goals.Fat, .10, paused, (energy * .25 / 9, energy * .40 / 9)),
            FiberBand(actual.Fiber, goals.Fiber, energy, assessFiber && !paused)
        ];
    }

    /// <summary>Assesses fibre against a minimum without imposing an upper limit.</summary>
    /// <param name="actual">Consumed fibre in grams.</param>
    /// <param name="goal">Daily fibre goal in grams.</param>
    /// <param name="energy">Daily energy goal in kilocalories.</param>
    /// <param name="assess">Whether to classify the intake.</param>
    /// <returns>The fibre threshold and optional assessment.</returns>
    private static NutrientBand FiberBand(double? actual, double? goal, double? energy, bool assess)
    {
        var floor = FiberFloor(goal, energy);
        string? assessment = null;
        if (assess && actual is double intake && floor is double minimum)
        {
            assessment = intake < minimum ? "Low" : "In range";
        }

        return new("Fibre", actual, goal, floor, null, null, assessment);
    }

    /// <summary>Caps the energy-based fibre minimum at the daily goal.</summary>
    /// <param name="fiber">Daily fibre goal in grams.</param>
    /// <param name="energy">Daily energy goal in kilocalories.</param>
    /// <returns>The minimum in grams, or null if either goal is unknown.</returns>
    private static double? FiberFloor(double? fiber, double? energy)
    {
        return fiber is double goal && energy is double kcal
            ? Math.Min(goal, Math.Max(25, Math.Ceiling(kcal * 0.004184 * 3)))
            : null;
    }

    /// <summary>Caps the weight-based protein minimum at the daily goal.</summary>
    /// <param name="targetWeight">Target weight in kilograms.</param>
    /// <param name="protein">Daily protein goal in grams.</param>
    /// <returns>The minimum in grams, or null if either input is unknown.</returns>
    private static double? ProteinFloor(double? targetWeight, double? protein)
    {
        return protein is double goal && targetWeight is double weight
            ? Math.Min(goal, Math.Ceiling(weight * 0.83))
            : null;
    }

    /// <summary>
    /// Rounds halves toward positive infinity as in JavaScript.
    /// </summary>
    /// <param name="value">The value to round.</param>
    /// <returns>The rounded integer value.</returns>
    private static double Round(double value)
    {
        var floor = Math.Floor(value);
        return value - floor >= .5 ? floor + 1 : floor;
    }

    /// <summary>
    /// Checks an inclusive range and rejects nonfinite inputs.
    /// </summary>
    /// <param name="value">The entered value.</param>
    /// <param name="minimum">The allowed minimum.</param>
    /// <param name="maximum">The allowed maximum.</param>
    /// <returns>Whether the value is within the range.</returns>
    private static bool InRange(double value, double minimum, double maximum)
    {
        return value >= minimum && value <= maximum;
    }

    /// <summary>
    /// Applies tolerance, optional reference limits and a minimum assessment threshold.
    /// </summary>
    /// <param name="name">The nutrient name.</param>
    /// <param name="actual">The consumed amount.</param>
    /// <param name="target">The target amount.</param>
    /// <param name="tolerance">The relative tolerance.</param>
    /// <param name="paused">Whether assessment is paused.</param>
    /// <param name="reference">The inclusive reference range, applied when both bounds are known.</param>
    /// <param name="minimum">An additional floor for the low threshold.</param>
    /// <returns>The metric's dynamic thresholds and assessment.</returns>
    private static NutrientBand Band(string name, double? actual, double? target, double tolerance, bool paused,
        (double? Min, double? Max) reference = default, double? minimum = null)
    {
        if (target is not double goal)
        {
            return new(name, actual, null, null, null, null, null);
        }

        var low = Math.Ceiling(goal * (1 - tolerance));
        var good = Math.Max(1, Math.Floor(goal * (1 + tolerance)));
        if (reference.Min is double min && reference.Max is double max && goal >= min && goal <= max)
        {
            low = Math.Max(low, Math.Ceiling(min));
            good = Math.Min(good, Math.Floor(max));
        }

        var high = Math.Max(good + 1, Math.Floor(goal * (1 + 2 * tolerance)));
        low = Math.Max(low, minimum ?? low);
        var assessment = AssessIntake(actual, paused, low, good, high);
        return new(name, actual, target, low, good, high, assessment);
    }

    /// <summary>Classifies intake using the inclusive limits of the nutrient band.</summary>
    /// <param name="actual">The amount consumed.</param>
    /// <param name="paused">Whether assessment is paused.</param>
    /// <param name="low">The lowest in-range amount.</param>
    /// <param name="good">The highest in-range amount.</param>
    /// <param name="high">The highest amount classified as high.</param>
    /// <returns>The classification, or null for paused or unknown intake.</returns>
    private static string? AssessIntake(double? actual, bool paused, double low, double good, double high)
    {
        if (paused || actual is not double value)
        {
            return null;
        }

        return value switch
        {
            _ when value < low => "Low",
            _ when value <= good => "In range",
            _ when value <= high => "High",
            _ => "Above target"
        };
    }
}
