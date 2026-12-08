using Microsoft.AspNetCore.Mvc;
using MomentumGroves.Controllers;

namespace MomentumGroves.Tests.Controllers;

[TestFixture]
public sealed class NavigationControllerTests
{
    /// <summary>
    /// Checks that each page controller renders its default view.
    /// </summary>
    /// <param name="controllerType">The controller whose index action is exercised.</param>
    [TestCase(typeof(HomeController))]
    [TestCase(typeof(FoodController))]
    [TestCase(typeof(WeightTrackingController))]
    [TestCase(typeof(TrainingController))]
    public void Index_ReturnsDefaultView(Type controllerType)
    {
        using var controller = (Controller)Activator.CreateInstance(controllerType)!;

        var result = controller switch
        {
            HomeController home => home.Index(),
            FoodController food => food.Index(),
            WeightTrackingController weight => weight.Index(),
            TrainingController training => training.Index(),
            _ => throw new ArgumentOutOfRangeException(nameof(controllerType))
        };

        Assert.That(result, Is.TypeOf<ViewResult>());
        Assert.That(((ViewResult)result).ViewName, Is.Null);
    }

    /// <summary>
    /// Checks that the phone action selects the training view and sets its phone layout flag.
    /// </summary>
    [Test]
    public void Phone_ReturnsTrainingViewWithPhoneLayout()
    {
        using var controller = new TrainingController();

        var result = (ViewResult)controller.Phone();

        Assert.That(result.ViewName, Is.EqualTo(nameof(TrainingController.Index)));
        Assert.That(result.ViewData["TrainingPhoneView"], Is.EqualTo(true));
    }
}
