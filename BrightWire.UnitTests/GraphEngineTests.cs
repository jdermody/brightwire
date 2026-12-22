using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BrightWire;
using BrightWire.ExecutionGraph.Engine;
using BrightWire.Models;
using BrightWire.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    /// <summary>
    /// End-to-end engine tests built on <see cref="GraphEngineTestBase"/>. These exercise the real
    /// execution engine over a tiny graph and assert that a full run surfaces every input row and returns
    /// the linear-algebra scope depth to its baseline (the happy path is balanced today; the early-break and
    /// mid-loop cancellation leak assertions are added with the A1 fix).
    /// </summary>
    public class GraphEngineTests : GraphEngineTestBase
    {
        [Fact]
        public async Task ExecuteProducesAllRowsAndBalancesScope()
        {
            var results = await RunExecuteAsync(batchSize: 2);
            results.Should().NotBeEmpty();
            results.Sum(r => r.Output.Length).Should().Be((int)Rows, "every input row should produce an output row");
            ScopeDepth.Should().Be(BaselineScopeDepth, "scope depth should return to baseline after a full run");
        }

        [Fact]
        public async Task ExecuteCanBeRunRepeatedly()
        {
            var first = await RunExecuteAsync();
            var second = await RunExecuteAsync();
            first.Sum(r => r.Output.Length).Should().Be((int)Rows);
            second.Sum(r => r.Output.Length).Should().Be((int)Rows);
            ScopeDepth.Should().Be(BaselineScopeDepth);
        }

        [Fact]
        public async Task PreCancelledExecuteProducesNoResults()
        {
            var results = await RunExecuteAsync(ct: new CancellationToken(canceled: true));
            results.Should().BeEmpty();
            ScopeDepth.Should().Be(BaselineScopeDepth);
        }

        [Fact]
        public async Task RecurrentInferencePersistsStateAcrossSteps()
        {
            // D2 regression: drive a recurrent inference graph one timestep at a time over a single
            // shared execution context (the Reber pattern). Each step runs under its own scope, so the
            // recurrent state stored in a memory slot must survive the step's scope pop and be read back
            // on the next step. Before the ownership fix this threw ObjectDisposedException (the stored
            // scope-tracked matrix was disposed by PopScope and then dereferenced on the next GetMemory).
            var trainingEngine = Factory.CreateTrainingEngine(Data, Factory.ErrorMetric.Quadratic);
            Factory.Connect(trainingEngine)
                .AddSimpleRecurrent(Factory.ReluActivation(), Hidden)
                .AddBackpropagation();
            var engine = Factory.CreateExecutionEngine(trainingEngine.Graph);
            var executionContext = engine.CreateExecutionContext();

            var input = new float[InputSize];
            input[0] = 1f;
            for (var step = 0; step < 10; step++) {
                var type = step == 0 ? MiniBatchSequenceType.SequenceStart : MiniBatchSequenceType.Standard;
                ExecutionResult? result = null;
                await foreach (var r in engine.ExecuteSingleSequentialStep(executionContext, (uint)step, input, type)) {
                    result = r;
                    break;
                }
                result.Should().NotBeNull($"step {step} should produce a result");
            }
            // the shared context must still be usable and the scope balanced after the sequence
            executionContext.Dispose();
            ScopeDepth.Should().Be(BaselineScopeDepth, "scope depth should return to baseline after the recurrent sequence");
        }

        [Fact]
        public async Task EarlyBreakReturnsScopeToBaselineAndAllowsSubsequentRun()
        {
            // A1: breaking out of the enumeration mid-run (disposing the async enumerator) must still
            // release every linear-algebra scope, and the engine must remain usable afterwards.
            await RunExecuteTakeFirstAsync();
            ScopeDepth.Should().Be(BaselineScopeDepth, "scope depth should return to baseline after an early break");

            var results = await RunExecuteAsync();
            results.Should().NotBeEmpty();
            ScopeDepth.Should().Be(BaselineScopeDepth, "a subsequent full run should also balance the scope");
        }
    }
}