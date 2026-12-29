using MomentumGroves.Core.Models.Achievements;

namespace MomentumGroves.Core.Achievements;

public static class AchievementCatalog
{
    public const int Version = 2;
    public const string FirstRep = "a001";
    // Reserve the original IDs and their badge prefixes until dated plan membership is available.
    public const string WeeklyWarrior = "a002";
    public const string IronRoutine = "a003";
    public const string IronVeteran = "a004";
    public const string SwoleMaster = "a005";
    public const string MealLogging = "a006";
    public const string EnergyBalance = "a007";
    public const string ProteinPower = "a008";
    public const string CarbControl = "a009";
    public const string FatChance = "a010";
    public const string FibreForce = "a011";
    public const string CompleteNutrition = "a012";
    public const string FoodCollector = "a013";
    public const string MasterChef = "a014";
    public const string PortionMaster = "a015";
    public const string NutritionJournal = "a016";
    public const string BalancedWeek = "a017";
    public const string BalancedMonth = "a018";
    public const string MasterNutritionist = "a019";
    public const string FirstStep = "a020";
    public const string ScaleCompanion = "a021";
    public const string WeightJourney = "a022";
    public const string WeightHistorian = "a023";
    public const string MasterOfBalance = "a024";
    public const string ANewBeginning = "a025";
    public const string MilestoneHunter = "a026";
    public const string GoalGetter = "a027";
    public const string RoadmapReady = "a028";
    public const string GettingCloser = "a029";
    public const string StayingOnTarget = "a030";
    public const string SmallVictories = "a031";
    public const string DoubleVictory = "a032";
    public const string LimitBreaker = "a033";

    public static IReadOnlyList<AchievementDefinition> All { get; } = Array.AsReadOnly<AchievementDefinition>(
    [
        new(FirstRep, "Training", "First Rep", "completed sessions",
            [new("a001.b1", 1, 10), new("a001.b2", 25, 50), new("a001.b3", 100, 100),
             new("a001.b4", 250, 250), new("a001.b5", 500, 500), new("a001.b6", 1000, 1000)]),
        new(IronVeteran, "Training", "Iron Veteran", "training days",
            [new("a004.b1", 1, 10), new("a004.b2", 30, 100), new("a004.b3", 100, 250),
             new("a004.b4", 365, 500), new("a004.b5", 1000, 1000)]),
        new(SwoleMaster, "Training", "Swole Master", "category mastered",
            [new("a005.b1", 1, 1000)], true),
        new(MealLogging, "Nutrition", "Meal Logging", "registered meals",
            [new("a006.b1", 1, 10), new("a006.b2", 25, 25), new("a006.b3", 100, 50),
             new("a006.b4", 500, 150), new("a006.b5", 1000, 250)]),
        new(EnergyBalance, "Nutrition", "Energy Balance", "green calorie days",
            [new("a007.b1", 10, 50), new("a007.b2", 30, 100), new("a007.b3", 100, 250),
             new("a007.b4", 250, 500), new("a007.b5", 365, 1000)]),
        new(ProteinPower, "Nutrition", "Protein Power", "green protein days",
            [new("a008.b1", 10, 50), new("a008.b2", 30, 100), new("a008.b3", 100, 250),
             new("a008.b4", 250, 500), new("a008.b5", 365, 1000)]),
        new(CarbControl, "Nutrition", "Carb Control", "green carbohydrate days",
            [new("a009.b1", 10, 50), new("a009.b2", 30, 100), new("a009.b3", 100, 250),
             new("a009.b4", 250, 500), new("a009.b5", 365, 1000)]),
        new(FatChance, "Nutrition", "Fat Chance", "green fat days",
            [new("a010.b1", 10, 50), new("a010.b2", 30, 100), new("a010.b3", 100, 250),
             new("a010.b4", 250, 500), new("a010.b5", 365, 1000)]),
        new(FibreForce, "Nutrition", "Fibre Force", "green fibre days",
            [new("a011.b1", 10, 50), new("a011.b2", 30, 100), new("a011.b3", 100, 250),
             new("a011.b4", 250, 500), new("a011.b5", 365, 1000)]),
        new(CompleteNutrition, "Nutrition", "Complete Nutrition", "days with all five assessments green",
            [new("a012.b1", 1, 50), new("a012.b2", 10, 100), new("a012.b3", 30, 200),
             new("a012.b4", 100, 250), new("a012.b5", 250, 500), new("a012.b6", 365, 1000)]),
        new(FoodCollector, "Nutrition", "Food Collector", "foods and drinks created",
            [new("a013.b1", 1, 10), new("a013.b2", 10, 25), new("a013.b3", 25, 50),
             new("a013.b4", 50, 100), new("a013.b5", 100, 250)]),
        new(MasterChef, "Nutrition", "Master Chef", "recipes created",
            [new("a014.b1", 1, 10), new("a014.b2", 5, 50), new("a014.b3", 10, 100),
             new("a014.b4", 25, 150), new("a014.b5", 50, 250)]),
        new(PortionMaster, "Nutrition", "Portion Master", "servings created",
            [new("a015.b1", 1, 10), new("a015.b2", 5, 25), new("a015.b3", 10, 50),
             new("a015.b4", 25, 100), new("a015.b5", 50, 250)]),
        new(NutritionJournal, "Nutrition", "Nutrition Journal", "days with intake",
            [new("a016.b1", 1, 10), new("a016.b2", 30, 50), new("a016.b3", 100, 150),
             new("a016.b4", 365, 500), new("a016.b5", 1000, 1000)]),
        new(BalancedWeek, "Nutrition", "Balanced Week", "fully green weeks",
            [new("a017.b1", 1, 50), new("a017.b2", 4, 100), new("a017.b3", 12, 250),
             new("a017.b4", 26, 500), new("a017.b5", 52, 1000)]),
        new(BalancedMonth, "Nutrition", "Balanced Month", "fully green months",
            [new("a018.b1", 1, 100), new("a018.b2", 3, 200), new("a018.b3", 6, 250),
             new("a018.b4", 12, 500), new("a018.b5", 24, 1000)]),
        new(MasterNutritionist, "Nutrition", "Master Nutritionist", "category mastered",
            [new("a019.b1", 1, 1000)], true),
        new(FirstStep, "Weight", "First Step", "actual weigh-in",
            [new("a020.b1", 1, 10)]),
        new(ScaleCompanion, "Weight", "Scale Companion", "weigh-in days",
            [new("a021.b1", 10, 25), new("a021.b2", 25, 50), new("a021.b3", 50, 100),
             new("a021.b4", 100, 250), new("a021.b5", 250, 500), new("a021.b6", 365, 1000)]),
        new(WeightJourney, "Weight", "Weight Journey", "kg towards goal",
            [new("a022.b1", 1, 25), new("a022.b2", 2, 50), new("a022.b3", 5, 100),
             new("a022.b4", 10, 250), new("a022.b5", 15, 500), new("a022.b6", 20, 1000)]),
        new(WeightHistorian, "Weight", "Weight Historian", "months with weigh-ins",
            [new("a023.b1", 1, 25), new("a023.b2", 3, 50), new("a023.b3", 6, 100),
             new("a023.b4", 12, 250), new("a023.b5", 24, 500), new("a023.b6", 36, 1000)]),
        new(MasterOfBalance, "Weight", "Master of Balance", "category mastered",
            [new("a024.b1", 1, 1000)], true),
        new(ANewBeginning, "Goals", "A New Beginning", "goal configured",
            [new("a025.b1", 1, 10)]),
        new(MilestoneHunter, "Goals", "Milestone Hunter", "% towards final goal",
            [new("a026.b1", 20, 50), new("a026.b2", 40, 100), new("a026.b3", 60, 250),
             new("a026.b4", 80, 500), new("a026.b5", 100, 1000)]),
        new(GoalGetter, "Goals", "Goal Getter", "final goal reached",
            [new("a027.b1", 1, 1500)]),
        new(RoadmapReady, "Goals", "Roadmap Ready", "milestone and final goal configured",
            [new("a028.b1", 1, 50)]),
        new(GettingCloser, "Goals", "Getting Closer", "% towards manual milestone",
            [new("a029.b1", 25, 50), new("a029.b2", 50, 100), new("a029.b3", 75, 200),
             new("a029.b4", 100, 250)]),
        new(StayingOnTarget, "Goals", "Staying on Target", "weigh-in days meeting final goal",
            [new("a030.b1", 7, 50), new("a030.b2", 14, 100), new("a030.b3", 30, 150),
             new("a030.b4", 90, 250), new("a030.b5", 180, 500), new("a030.b6", 365, 1000)]),
        new(SmallVictories, "Goals", "Small Victories", "days closer than starting weight",
            [new("a031.b1", 1, 10), new("a031.b2", 10, 50), new("a031.b3", 30, 100),
             new("a031.b4", 100, 250), new("a031.b5", 250, 500), new("a031.b6", 365, 1000)]),
        new(DoubleVictory, "Goals", "Double Victory", "milestone and final goal reached",
            [new("a032.b1", 1, 500)]),
        new(LimitBreaker, "Goals", "Limit Breaker", "category mastered",
            [new("a033.b1", 1, 1000)], true)
    ]);

    /// <summary>Replaces the first unreachable kilogram threshold with the exact intended change.</summary>
    /// <param name="series">The original journey definition.</param>
    /// <param name="limit">The absolute difference between start and target.</param>
    /// <returns>Applicable badges with their original tier identities and point values.</returns>
    public static AchievementDefinition Journey(AchievementDefinition series, decimal limit)
    {
        if (limit <= 0 || limit >= series.Badges[^1].Threshold)
        {
            return series;
        }

        var badges = series.Badges.TakeWhile(b => b.Threshold < limit).ToList();
        badges.Add(series.Badges[badges.Count] with { Threshold = limit });
        return series with { Badges = badges };
    }
}
