using MomentumGroves.Core.Models.Nutrition;

namespace MomentumGroves.Core.Nutrition;

public static class NutritionCalculator
{
    /// <summary>
    /// Calculates the web calculator's targets and optional statistics from validated inputs.
    /// </summary>
    /// <param name="profile">The calculator inputs.</param>
    /// <returns>The targets, energy statistics and macro shares.</returns>
    public static NutritionCalculation Calculate(NutritionProfile profile)
    {
        if (!InRange(profile.Weight, 20, 500) || !InRange(profile.TargetWeight, 20,
                500) || !InRange(profile.Height, 100, 250) ||
            profile.Age is < 18 or > 110 || profile.Sex is not ("male" or "female") ||
            profile.TrainingDays is < 0 or > 7 ||
            !double.IsFinite(profile.Deficit) || profile.Deficit < 0 ||
            !InRange(profile.ProteinFactor, 0.8, 2.5) ||
            !InRange(profile.FatPercent, 15, 45) ||
            profile.BodyFatPercent is double bodyFat && !InRange(bodyFat, 0.1, 99.9))
        {
            throw new ArgumentException("Check the calculator inputs and their allowed ranges.");
        }

        var maintenance = Round(BasalMetabolicRate(profile) * ActivityFactor(profile));
        var kcal = maintenance - profile.Deficit;
        var protein = Round(profile.TargetWeight * profile.ProteinFactor);
        var fat = Round(kcal * profile.FatPercent / 100 / 9);
        var carbs = Round((kcal - protein * 4 - fat * 9) / 4);
        if (kcal < 1200 || carbs < 0)
        {
            throw new ArgumentException("The target must have at least 1,200 kcal and nonnegative carbohydrates.");
        }

        return Describe(new(profile, new(kcal, protein, carbs, fat, 30)));
    }

    /// <summary>
    /// Computes display statistics for a target using its own saved profile and goals.
    /// </summary>
    /// <param name="target">The applicable target snapshot.</param>
    /// <returns>The target and its derived statistics.</returns>
    public static NutritionCalculation Describe(NutritionTarget target)
    {
        var profile = target.Profile;
        var rawBmr = BasalMetabolicRate(profile);
        var maintenance = Round(rawBmr * ActivityFactor(profile));
        var goals = target.Goals;
        var macroEnergy = new[] { (goals.Protein ?? 0) * 4, (goals.Carbs ?? 0) * 4, (goals.Fat ?? 0) * 9 };
        var total = macroEnergy.Sum();
        double? bmi = profile.IncludeBmi ? BodyMassIndex(profile.Weight, profile.Height) : null;
        double? loss = null;
        if (profile.BodyFatPercent is double percent && InRange(percent, .1, 99.9)
                                                     && goals.Kcal is double kcal)
        {
            var fatMass = profile.Weight * percent / 100;
            var fatShare = fatMass / (fatMass + 10.4);
            loss = (maintenance - kcal) * 7 * 0.004184 / (fatShare * 39.5 + (1 - fatShare) * 7.6);
        }

        return new(target, Round(rawBmr), maintenance, loss, bmi,
            bmi switch
            {
                null => null,
                < 18.5 => "Underweight",
                < 25 => "Healthy weight",
                < 30 => "Overweight",
                < 35 => "Obesity class I",
                < 40 => "Obesity class II",
                _ => "Obesity class III"
            }, macroEnergy.Select(energy => total > 0 ? Round(100 * energy / total) : 0).ToArray());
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
        Nutrients? actual = null,
        bool paused = false, bool assessFiber = true)
    {
        var energy = goals?.Kcal;
        var protein = goals?.Protein;
        var fiber = goals?.Fiber;
        double? proteinFloor = protein is double goal && targetWeight is double weight
            ? Math.Min(goal, Math.Ceiling(weight * 0.83))
            : null;
        double? fiberFloor = fiber is double fiberGoal && energy is double kcal
            ? Math.Min(fiberGoal, Math.Max(25, Math.Ceiling(kcal * 0.004184 * 3)))
            : null;
        return
        [
            Band("Calories", actual?.Kcal, energy, .05, paused),
            
            Band("Protein", actual?.Protein, protein, .10, paused, energy * .10 / 4,
                energy * .20 / 4, proteinFloor),
            
            Band("Carbohydrates", actual?.Carbs, goals?.Carbs, .10, paused,
                energy * .45 / 4, energy * .60 / 4),
            
            Band("Fat", actual?.Fat, goals?.Fat, .10, paused, energy * .25 / 9,
                energy * .40 / 9),
            
            new("Fibre", actual?.Fiber, fiber, fiberFloor, null, null,
                paused || !assessFiber || actual?.Fiber is not double intake ||
                fiberFloor is not double floor ? null :
                intake < floor ? "Low" : "In range")
        ];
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
    /// <param name="referenceMin">The lower reference bound.</param>
    /// <param name="referenceMax">The upper reference bound.</param>
    /// <param name="minimum">An additional floor for the low threshold.</param>
    /// <returns>The metric's dynamic thresholds and assessment.</returns>
    private static NutrientBand Band(string name, double? actual, double? target, double tolerance, bool paused,
        double? referenceMin = null, double? referenceMax = null, double? minimum = null)
    {
        if (target is not double goal)
        {
            return new(name, actual, null, null, null, null, null);
        }

        var low = Math.Ceiling(goal * (1 - tolerance));
        var good = Math.Max(1, Math.Floor(goal * (1 + tolerance)));
        if (referenceMin is double min && referenceMax is double max && goal >= min && goal <= max)
        {
            low = Math.Max(low, Math.Ceiling(min));
            good = Math.Min(good, Math.Floor(max));
        }

        var high = Math.Max(good + 1, Math.Floor(goal * (1 + 2 * tolerance)));
        low = Math.Max(low, minimum ?? low);
        var assessment = paused || actual is not double value ? null :
            value < low ? "Low" :
            value <= good ? "In range" :
            value <= high ? "High" : "Above target";
        return new(name, actual, target, low, good, high, assessment);
    }
}