using BrightData.UnitTests.Helper;
using AwesomeAssertions;
using System;
using Xunit;

namespace BrightData.UnitTests
{
    public class CostFunctionTests : UnitTestBase
    {
        [Fact]
        public void MSE_Same()
        {
            var lap = _context.LinearAlgebraProvider;
            var x1 = lap.CreateSegment(10, 0.5f);
            var x2 = lap.CreateSegment(10, 0.5f);
            var mse = lap.CreateMeanSquaredErrorCostFunction();
            var cost = mse.Cost(x1, x2);
            cost.Should().Be(0f);
        }

        [Fact]
        public void MSE_Different()
        {
            var lap = _context.LinearAlgebraProvider;
            var x1 = lap.CreateSegment(10, 0.6f);
            var x2 = lap.CreateSegment(10, 0.5f);
            var x3 = lap.CreateSegment(10, 0.4f);
            var mse = lap.CreateMeanSquaredErrorCostFunction();
            var cost1 = mse.Cost(x1, x2);
            cost1.Should().NotBe(0f);

            var cost2 = mse.Cost(x1, x3);
            cost2.Should().NotBe(0f);

            cost2.Should().BeGreaterThan(cost1);
        }

        [Fact]
        public void MSE_NaNInput_PropagatesNaN()
        {
            // NaN is deliberately not sanitised in the cost so that callers (e.g. clustering
            // strategies) can detect when values have degenerated
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(float.NaN, 0.5f);
            var expected = lap.CreateSegment(0.5f, 0.5f);
            var mse = lap.CreateMeanSquaredErrorCostFunction();
            var cost = mse.Cost(predicted, expected);
            float.IsNaN(cost).Should().BeTrue();
        }

        [Fact]
        public void CrossEntropy_True()
        {
            var lap = _context.LinearAlgebraProvider;
            var x1 = lap.CreateSegment(10, 1f);
            var x2 = lap.CreateSegment(10, 1f);
            var mse = lap.CreateCrossEntropyCostFunction();
            var cost = mse.Cost(x1, x2);
            cost.Should().Be(0f);
        }

        [Fact]
        public void CrossEntropy_False()
        {
            var lap = _context.LinearAlgebraProvider;
            var x1 = lap.CreateSegment(10, 0f);
            var x2 = lap.CreateSegment(10, 0f);
            var mse = lap.CreateCrossEntropyCostFunction();
            var cost = mse.Cost(x1, x2);
            cost.Should().Be(0f);
        }

        [Fact]
        public void CrossEntropy_Different()
        {
            var lap = _context.LinearAlgebraProvider;
            var x1 = lap.CreateSegment(10, 0.6f);
            var x2 = lap.CreateSegment(10, 0.5f);
            var x3 = lap.CreateSegment(10, 0.4f);
            var mse = lap.CreateCrossEntropyCostFunction();
            var cost1 = mse.Cost(x1, x2);
            cost1.Should().NotBe(0f);

            var cost2 = mse.Cost(x1, x3);
            cost2.Should().NotBe(0f);

            cost2.Should().BeGreaterThan(cost1);
        }

        [Fact]
        public void CrossEntropy_OutOfRangePredictions_AreClamped()
        {
            var lap = _context.LinearAlgebraProvider;
            // predictions outside [0, 1] are clamped, so the cost stays finite instead of becoming NaN
            var predicted = lap.CreateSegment(1.5f, -0.5f);
            var expected = lap.CreateSegment(0f, 1f);
            var ce = lap.CreateCrossEntropyCostFunction();
            var cost = ce.Cost(predicted, expected);
            // element 0: y=0, p clamped to 1 -> -log(epsilon) ~ 18.42
            // element 1: y=1, p clamped to 0 -> -log(epsilon) ~ 18.42
            cost.Should().BeApproximately(18.42f, 0.05f);
        }

        [Fact]
        public void HingeLoss_Same()
        {
            var lap = _context.LinearAlgebraProvider;
            var x1 = lap.CreateSegment(10, 1f);
            var x2 = lap.CreateSegment(10, 1f);
            var hingeloss = lap.CreateHingeLossCostFunction();
            var cost = hingeloss.Cost(x1, x2);
            cost.Should().Be(0f);
        }

        [Fact]
        public void HingeLoss_Different()
        {
            var lap = _context.LinearAlgebraProvider;
            var x1 = lap.CreateSegment(10, 1f);
            var x2 = lap.CreateSegment(10, -1f);
            var hingeloss = lap.CreateHingeLossCostFunction();
            var cost = hingeloss.Cost(x1, x2);
            // Margin = y * f(x) = 1 * (-1) = -1
            // Loss = max(0, 1 - margin) = max(0, 1-(-1)) = max(0, 2) = 2
            cost.Should().Be(2f);
        }

        [Fact]
        public void HingeLoss_MarginGreaterThanOne()
        {
            var lap = _context.LinearAlgebraProvider;
            var x1 = lap.CreateSegment(10, 2f); // prediction > 1 for class 1
            var x2 = lap.CreateSegment(10, 1f); // expected class 1
            var hingeloss = lap.CreateHingeLossCostFunction();
            var cost = hingeloss.Cost(x1, x2);
            // Margin = y * f(x) = 1 * 2 = 2 > 1
            // Loss = max(0, 1 - margin) = max(0, 1-2) = max(0, -1) = 0
            cost.Should().Be(0f);
        }

        [Fact]
        public void HuberLoss_SmallError()
        {
            var lap = _context.LinearAlgebraProvider;
            var x1 = lap.CreateSegment(10, 1.0f); // prediction
            var x2 = lap.CreateSegment(10, 1.2f); // expected (small error)
            var huberloss = lap.CreateHuberLossCostFunction();
            var cost = huberloss.Cost(x1, x2);
            // Error = 1.2 - 1.0 = 0.2
            // Since |error| = 0.2 < delta (default=1), use quadratic: 0.5 * 0.2^2 = 0.02
            cost.Should().BeApproximately(0.02f, 8);
        }

        [Fact]
        public void HuberLoss_LargeError()
        {
            var lap = _context.LinearAlgebraProvider;
            var x1 = lap.CreateSegment(10, 1.0f); // prediction
            var x2 = lap.CreateSegment(10, 3.0f); // expected (large error)
            var huberloss = lap.CreateHuberLossCostFunction();
            var cost = huberloss.Cost(x1, x2);
            // Error = 3.0 - 1.0 = 2.0
            // Since |error| = 2.0 > delta (default=1), use linear: 1 * (2.0 - 0.5*1) = 1.5
            cost.Should().Be(1.5f);
        }

        [Fact]
        public void HuberLoss_CustomDelta()
        {
            var lap = _context.LinearAlgebraProvider;
            var x1 = lap.CreateSegment(10, 1.0f); // prediction
            var x2 = lap.CreateSegment(10, 3.0f); // expected (large error)
            var huberloss = lap.CreateHuberLossCostFunction(0.5f);
            var cost = huberloss.Cost(x1, x2);
            // Error = 3.0 - 1.0 = 2.0
            // Since |error| = 2.0 > delta (0.5), use linear: 0.5 * (2.0 - 0.5*0.5) = 0.5 * 1.75 = 0.875
            cost.Should().Be(0.875f);
        }

        // ========== MSE Gradient Tests ==========

        [Fact]
        public void MSE_Gradient_SameValues()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(0.5f, 0.5f, 0.5f);
            var expected = lap.CreateSegment(0.5f, 0.5f, 0.5f);
            var mse = lap.CreateMeanSquaredErrorCostFunction();
            var gradient = mse.Gradient(predicted, expected);
            // Gradient = expected - predicted = [0, 0, 0] (per-element error signal, no 1/N)
            ((float?)gradient[0]).Should().BeApproximately(0f, 1e-5f);
            ((float?)gradient[1]).Should().BeApproximately(0f, 1e-5f);
            ((float?)gradient[2]).Should().BeApproximately(0f, 1e-5f);
        }

        [Fact]
        public void MSE_Gradient_ConstantDifference()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(0f, 0f, 0f);
            var expected = lap.CreateSegment(1f, 1f, 1f);
            var mse = lap.CreateMeanSquaredErrorCostFunction();
            var gradient = mse.Gradient(predicted, expected);
            // Gradient = expected - predicted = [1, 1, 1] (per-element error signal, no 1/N)
            var expectedGrad = 1f;
            ((float?)gradient[0]).Should().BeApproximately(expectedGrad, 1e-5f);
            ((float?)gradient[1]).Should().BeApproximately(expectedGrad, 1e-5f);
            ((float?)gradient[2]).Should().BeApproximately(expectedGrad, 1e-5f);
        }

        [Fact]
        public void MSE_Gradient_MixedValues()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(1f, 2f, 3f);
            var expected = lap.CreateSegment(4f, 5f, 6f);
            var mse = lap.CreateMeanSquaredErrorCostFunction();
            var gradient = mse.Gradient(predicted, expected);
            // Gradient = expected - predicted = [3, 3, 3] (per-element error signal, no 1/N)
            ((float?)gradient[0]).Should().BeApproximately(3f, 1e-5f);
            ((float?)gradient[1]).Should().BeApproximately(3f, 1e-5f);
            ((float?)gradient[2]).Should().BeApproximately(3f, 1e-5f);
        }

        [Fact]
        public void MSE_Gradient_NegativeDifference()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(3f, 2f, 1f);
            var expected = lap.CreateSegment(1f, 2f, 3f);
            var mse = lap.CreateMeanSquaredErrorCostFunction();
            var gradient = mse.Gradient(predicted, expected);
            // Gradient = expected - predicted = [-2, 0, 2] (per-element error signal, no 1/N)
            ((float?)gradient[0]).Should().BeApproximately(-2f, 1e-5f);
            ((float?)gradient[1]).Should().BeApproximately(0f, 1e-5f);
            ((float?)gradient[2]).Should().BeApproximately(2f, 1e-5f);
        }

        // ========== CrossEntropy Gradient Tests ==========

        [Fact]
        public void CrossEntropy_Gradient_SameValues()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(1f, 1f, 1f);
            var expected = lap.CreateSegment(1f, 1f, 1f);
            var ce = lap.CreateCrossEntropyCostFunction();
            var gradient = ce.Gradient(predicted, expected);
            // Gradient = expected - predicted = [0, 0, 0]
            ((float?)gradient[0]).Should().BeApproximately(0f, 1e-5f);
            ((float?)gradient[1]).Should().BeApproximately(0f, 1e-5f);
            ((float?)gradient[2]).Should().BeApproximately(0f, 1e-5f);
        }

        [Fact]
        public void CrossEntropy_Gradient_AllZero()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(0f, 0f, 0f);
            var expected = lap.CreateSegment(0f, 0f, 0f);
            var ce = lap.CreateCrossEntropyCostFunction();
            var gradient = ce.Gradient(predicted, expected);
            // Gradient = expected - predicted = [0, 0, 0]
            ((float?)gradient[0]).Should().BeApproximately(0f, 1e-5f);
            ((float?)gradient[1]).Should().BeApproximately(0f, 1e-5f);
            ((float?)gradient[2]).Should().BeApproximately(0f, 1e-5f);
        }

        [Fact]
        public void CrossEntropy_Gradient_MixedBinary()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(0.8f, 0.3f, 0.6f);
            var expected = lap.CreateSegment(1f, 0f, 1f);
            var ce = lap.CreateCrossEntropyCostFunction();
            var gradient = ce.Gradient(predicted, expected);
            // Gradient = expected - predicted = [0.2, -0.3, 0.4]
            ((float?)gradient[0]).Should().BeApproximately(0.2f, 1e-5f);
            ((float?)gradient[1]).Should().BeApproximately(-0.3f, 1e-5f);
            ((float?)gradient[2]).Should().BeApproximately(0.4f, 1e-5f);
        }

        [Fact]
        public void CrossEntropy_Gradient_Probabilities()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(0.9f, 0.1f, 0.5f);
            var expected = lap.CreateSegment(1f, 0f, 0f);
            var ce = lap.CreateCrossEntropyCostFunction();
            var gradient = ce.Gradient(predicted, expected);
            // Gradient = expected - predicted = [0.1, -0.1, -0.5]
            ((float?)gradient[0]).Should().BeApproximately(0.1f, 1e-5f);
            ((float?)gradient[1]).Should().BeApproximately(-0.1f, 1e-5f);
            ((float?)gradient[2]).Should().BeApproximately(-0.5f, 1e-5f);
        }

        // ========== HingeLoss Gradient Tests ==========

        [Fact]
        public void HingeLoss_Gradient_CorrectClassification()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(2f, 3f, 1.5f);
            var expected = lap.CreateSegment(1f, 1f, 1f);
            var hl = lap.CreateHingeLossCostFunction();
            var gradient = hl.Gradient(predicted, expected);
            // Margin = y * f(x) = [2, 3, 1.5], all >= 1, so error signal = [0, 0, 0]
            ((float?)gradient[0]).Should().BeApproximately(0f, 1e-5f);
            ((float?)gradient[1]).Should().BeApproximately(0f, 1e-5f);
            ((float?)gradient[2]).Should().BeApproximately(0f, 1e-5f);
        }

        [Fact]
        public void HingeLoss_Gradient_Misclassification()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(-1f, -1f, -1f);
            var expected = lap.CreateSegment(1f, 1f, 1f);
            var hl = lap.CreateHingeLossCostFunction();
            var gradient = hl.Gradient(predicted, expected);
            // Margin = y * f(x) = [-1, -1, -1], all < 1, so error signal = +y = [+1, +1, +1]
            // (adding the signal to the predictions pushes them towards the expected label)
            ((float?)gradient[0]).Should().BeApproximately(1f, 1e-5f);
            ((float?)gradient[1]).Should().BeApproximately(1f, 1e-5f);
            ((float?)gradient[2]).Should().BeApproximately(1f, 1e-5f);
        }

        [Fact]
        public void HingeLoss_Gradient_MixedMargin()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(2f, 0.5f, -0.5f);
            var expected = lap.CreateSegment(1f, 1f, 1f);
            var hl = lap.CreateHingeLossCostFunction();
            var gradient = hl.Gradient(predicted, expected);
            // Margin = [2, 0.5, -0.5]: first >= 1 (signal=0), rest < 1 (signal=+y=+1)
            ((float?)gradient[0]).Should().BeApproximately(0f, 1e-5f);
            ((float?)gradient[1]).Should().BeApproximately(1f, 1e-5f);
            ((float?)gradient[2]).Should().BeApproximately(1f, 1e-5f);
        }

        [Fact]
        public void HingeLoss_Gradient_NegativeLabels()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(1f, -2f);
            var expected = lap.CreateSegment(-1f, -1f);
            var hl = lap.CreateHingeLossCostFunction();
            var gradient = hl.Gradient(predicted, expected);
            // Margin = y * f(x) = [-1, 2]: first < 1 (signal = y = -1), second >= 1 (signal = 0)
            ((float?)gradient[0]).Should().BeApproximately(-1f, 1e-5f);
            ((float?)gradient[1]).Should().BeApproximately(0f, 1e-5f);
        }

        // ========== HuberLoss Gradient Tests ==========

        [Fact]
        public void HuberLoss_Gradient_SmallError()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(1f, 1f, 1f);
            var expected = lap.CreateSegment(1.2f, 1.1f, 1.3f);
            var hl = lap.CreateHuberLossCostFunction();
            var gradient = hl.Gradient(predicted, expected);
            // diff = expected - predicted = [0.2, 0.1, 0.3], |diff| <= delta(1.0)
            // Error signal = +diff = [0.2, 0.1, 0.3] (points from prediction towards expected)
            ((float?)gradient[0]).Should().BeApproximately(0.2f, 1e-5f);
            ((float?)gradient[1]).Should().BeApproximately(0.1f, 1e-5f);
            ((float?)gradient[2]).Should().BeApproximately(0.3f, 1e-5f);
        }

        [Fact]
        public void HuberLoss_Gradient_LargeError()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(1f, 1f, 1f);
            var expected = lap.CreateSegment(5f, -3f, 10f);
            var hl = lap.CreateHuberLossCostFunction();
            var gradient = hl.Gradient(predicted, expected);
            // diff = [4, -4, 9], |diff| > delta(1.0) for all
            // Error signal = +sign(diff) * delta = [1, -1, 1]
            ((float?)gradient[0]).Should().BeApproximately(1f, 1e-5f);
            ((float?)gradient[1]).Should().BeApproximately(-1f, 1e-5f);
            ((float?)gradient[2]).Should().BeApproximately(1f, 1e-5f);
        }

        [Fact]
        public void HuberLoss_Gradient_MixedError()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(1f, 2f, 3f);
            var expected = lap.CreateSegment(1.5f, 5f, 2.5f);
            var hl = lap.CreateHuberLossCostFunction();
            var gradient = hl.Gradient(predicted, expected);
            // diff = [0.5, 3, -0.5]: first |0.5|<=1 (signal=0.5), second |3|>1 (signal=1), third |-0.5|<=1 (signal=-0.5)
            ((float?)gradient[0]).Should().BeApproximately(0.5f, 1e-5f);
            ((float?)gradient[1]).Should().BeApproximately(1f, 1e-5f);
            ((float?)gradient[2]).Should().BeApproximately(-0.5f, 1e-5f);
        }

        [Fact]
        public void HuberLoss_Gradient_CustomDelta()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(1f, 1f);
            var expected = lap.CreateSegment(2f, 5f);
            var hl = lap.CreateHuberLossCostFunction(2.0f);
            var gradient = hl.Gradient(predicted, expected);
            // diff = [1, 4]: |1|<=2 (signal=1), |4|>2 (signal=2)
            ((float?)gradient[0]).Should().BeApproximately(1f, 1e-5f);
            ((float?)gradient[1]).Should().BeApproximately(2f, 1e-5f);
        }

        [Fact]
        public void HuberLoss_Gradient_ZeroError()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(1f, 2f, 3f);
            var expected = lap.CreateSegment(1f, 2f, 3f);
            var hl = lap.CreateHuberLossCostFunction();
            var gradient = hl.Gradient(predicted, expected);
            // diff = [0, 0, 0], gradient = [0, 0, 0]
            ((float?)gradient[0]).Should().BeApproximately(0f, 1e-5f);
            ((float?)gradient[1]).Should().BeApproximately(0f, 1e-5f);
            ((float?)gradient[2]).Should().BeApproximately(0f, 1e-5f);
        }

        // ========== Size Validation Tests ==========

        [Fact]
        public void CostFunction_MismatchedSizes_Throws()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(0.5f, 0.5f);
            var expected = lap.CreateSegment(0.5f, 0.5f, 0.5f);

            var costFunctions = new ICostFunction<float>[] {
                lap.CreateMeanSquaredErrorCostFunction(),
                lap.CreateMeanAbsoluteErrorCostFunction(),
                lap.CreateCrossEntropyCostFunction(),
                lap.CreateCategoricalCrossEntropyCostFunction(2),
                lap.CreateHingeLossCostFunction(),
                lap.CreateHuberLossCostFunction()
            };

            foreach (var costFunction in costFunctions)
            {
                Action cost = () => costFunction.Cost(predicted, expected);
                cost.Should().Throw<ArgumentException>();

                Action gradient = () => costFunction.Gradient(predicted, expected);
                gradient.Should().Throw<ArgumentException>();
            }
        }

        // ========== MeanAbsoluteError Tests ==========

        [Fact]
        public void MAE_Simple()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(0f, 0f, 0f);
            var expected = lap.CreateSegment(1f, -2f, 3f);
            var mae = lap.CreateMeanAbsoluteErrorCostFunction();
            // mean(|expected - predicted|) = (1 + 2 + 3) / 3 = 2
            mae.Cost(predicted, expected).Should().Be(2f);
        }

        [Fact]
        public void MAE_Gradient_IsSignOfDifference()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(0f, 0f, 0f);
            var expected = lap.CreateSegment(1f, -2f, 0f);
            var mae = lap.CreateMeanAbsoluteErrorCostFunction();
            var gradient = mae.Gradient(predicted, expected);
            // per-element sign of (expected - predicted) = [1, -1, 0]
            ((float?)gradient[0]).Should().BeApproximately(1f, 1e-5f);
            ((float?)gradient[1]).Should().BeApproximately(-1f, 1e-5f);
            ((float?)gradient[2]).Should().BeApproximately(0f, 1e-5f);
        }

        // ========== CategoricalCrossEntropy Tests ==========

        [Fact]
        public void CategoricalCrossEntropy_TwoSamples()
        {
            var lap = _context.LinearAlgebraProvider;
            // two samples of two classes: sample 0 is confidently correct, sample 1 is not
            var predicted = lap.CreateSegment(0.9f, 0.1f, 0.8f, 0.2f);
            var expected = lap.CreateSegment(1f, 0f, 0f, 1f);
            var ce = lap.CreateCategoricalCrossEntropyCostFunction(2);
            var cost = ce.Cost(predicted, expected);
            // mean of -log(0.9) ~ 0.105 and -log(0.2) ~ 1.609 = 0.857
            cost.Should().BeApproximately(0.857f, 0.01f);
        }

        [Fact]
        public void CategoricalCrossEntropy_OutOfRangePredictions_AreClamped()
        {
            var lap = _context.LinearAlgebraProvider;
            // predictions outside [0, 1] are clamped: 1.5 -> 1 (y=0, no penalty), -0.5 -> epsilon (y=1)
            var predicted = lap.CreateSegment(1.5f, -0.5f);
            var expected = lap.CreateSegment(0f, 1f);
            var ce = lap.CreateCategoricalCrossEntropyCostFunction(2);
            var cost = ce.Cost(predicted, expected);
            // -log(epsilon) ~ 18.42 for the clamped low prediction
            cost.Should().BeApproximately(18.42f, 0.05f);
        }

        [Fact]
        public void CategoricalCrossEntropy_NotMultipleOfNumClasses_Throws()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(0.5f, 0.5f, 0.5f);
            var expected = lap.CreateSegment(1f, 0f, 0f);
            var ce = lap.CreateCategoricalCrossEntropyCostFunction(2);
            Action cost = () => ce.Cost(predicted, expected);
            cost.Should().Throw<ArgumentException>();
        }

        [Fact]
        public void CategoricalCrossEntropy_Gradient_IsExpectedMinusPredicted()
        {
            var lap = _context.LinearAlgebraProvider;
            var predicted = lap.CreateSegment(0.8f, 0.2f);
            var expected = lap.CreateSegment(1f, 0f);
            var ce = lap.CreateCategoricalCrossEntropyCostFunction(2);
            var gradient = ce.Gradient(predicted, expected);
            // Gradient = expected - predicted = [0.2, -0.2] (per-element error signal, no 1/N)
            ((float?)gradient[0]).Should().BeApproximately(0.2f, 1e-5f);
            ((float?)gradient[1]).Should().BeApproximately(-0.2f, 1e-5f);
        }

    }
}
