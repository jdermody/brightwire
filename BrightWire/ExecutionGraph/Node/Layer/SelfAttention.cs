using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BrightData;
using BrightData.Helper;
using BrightData.LinearAlgebra;
using BrightWire.ExecutionGraph.Helper;
using BrightWire.ExecutionGraph.Node.Input;

namespace BrightWire.ExecutionGraph.Node.Layer
{
    /// <summary>
    /// Implementation of self attention from: https://arxiv.org/abs/1409.0473
    /// </summary>
    class SelfAttention(LinearAlgebraProvider<float> lap, string encoderName, string decoderName, FeedForward layer, string? name, string? id = null)
        : NodeBase(name, id), IHaveFeedForward
    {
        LinearAlgebraProvider<float> _lap = lap;
        string _encoderName               = encoderName;
        string _decoderName               = decoderName;
        FeedForward _layer                = layer;

        class Backpropagation(SelfAttention source, uint position, List<(IMatrix<float> EncoderState, IMatrix<float> CombinedState)> weights)
            : SingleBackpropagationBase<SelfAttention>(source)
        {
            protected override IGraphData Backpropagate(IGraphData errorSignal, IGraphContext context)
            {
                var (left, right) = errorSignal.GetMatrix().SplitAtColumn(position);

                // Accumulate one averaged gradient per error type across all encoder states, then
                // report each exactly once. Reporting once per state (as before) relied on
                // LearningContext.ApplyUpdates averaging the group, and the reshapes handed to
                // AddError were views into `using` temporaries disposed at the end of each loop
                // iteration — before ApplyUpdates ever ran. Clone into owned accumulators so the
                // errors stay alive, and divide by the state count so the effective step is the
                // mean gradient (not SequenceCount x the learning rate).
                var learningContext = context.LearningContext!;
                IMatrix<float>? totalBias = null;
                IMatrix<float>? totalWeight = null;
                foreach (var (encoderState, combinedState) in weights) {
                    using var err = encoderState.PointwiseMultiply(right);
                    using var errRows = err.RowSums();
                    errRows.MultiplyInPlace(1f / err.ColumnCount);

                    using var feedForwardError = errRows.SoftmaxDerivative();
                    using var feedForwardError2 = feedForwardError.ColumnSums();
                    using var collapsed = combinedState.TransposeThisAndMultiply(feedForwardError);
                    using var rowSums = collapsed.RowSums();
                    rowSums.MultiplyInPlace(1f / feedForwardError.ColumnCount);

                    var biasError = feedForwardError2.Reshape(null, 1).Clone();
                    var weightError = rowSums.Reshape(null, 1).Clone();
                    if (totalBias is null) {
                        totalBias = biasError;
                        totalWeight = weightError;
                    } else {
                        totalBias.AddInPlace(biasError);
                        totalWeight!.AddInPlace(weightError);
                        biasError.Dispose();
                        weightError.Dispose();
                    }
                }

                if (totalBias is not null && totalWeight is not null) {
                    var scale = 1f / weights.Count;
                    totalBias.MultiplyInPlace(scale);
                    totalWeight.MultiplyInPlace(scale);
                    learningContext.AddError(NodeErrorType.Bias, _source, totalBias);
                    learningContext.AddError(NodeErrorType.Weight, _source, totalWeight);
                }

                return left.AsGraphData();
            }
        }

        public override void ApplyError(NodeErrorType type, ITensor<float> delta, ILearningContext context) => _layer.ApplyError(type, delta, context);

        public override (NodeBase FromNode, IGraphData Output, Func<IBackpropagate>? BackProp) ForwardSingleStep(IGraphData signal, uint channel, IGraphContext context, NodeBase? source)
        {
            var currentIndex = context.BatchSequence.SequenceIndex;

            // get the previous decoder state
            IMatrix<float>? decoderHiddenState = null;
            if (currentIndex == 0) {
                if (FindByName(_decoderName) is IHaveMemoryNode { Memory: MemoryFeeder decoderMemory })
                    decoderHiddenState = context.ExecutionContext.GetMemory(decoderMemory.Id);
            }
            else {
                var previousContext = context.BatchSequence.MiniBatch.GetSequenceAtIndex(currentIndex - 1).GraphContext;
                decoderHiddenState = previousContext?.GetData("hidden-forward").Single(d => d.Name == _decoderName).Data.GetMatrix();
            }
            if (decoderHiddenState == null)
                throw new KeyNotFoundException("Not able to find the decoder hidden state");
 
            // attend to each encoder hidden state
            var previous = context.BatchSequence.MiniBatch.PreviousMiniBatch ?? throw new InvalidOperationException("No previous mini batch");

            IMatrix<float>? weights = null;
            var encoderStates = new List<IMatrix<float>>();
            var inputs = new List<IMatrix<float>>();
            for (uint i = 0, len = previous.SequenceCount; i < len; i++) {
                var sequence = previous.GetSequenceAtIndex(i);
                var encoderState = sequence.GraphContext!.GetData("hidden-forward").Single(d => d.Name == _encoderName).Data.GetMatrix();
                var combined = decoderHiddenState.ConcatRight(encoderState);
                var output = _layer.Forward(combined);

                if (weights == null)
                    weights = output;
                else {
                    var next = weights.ConcatRight(output);
                    weights.Dispose();
                    weights = next;
                }
                encoderStates.Add(encoderState);
                inputs.Add(combined);
            }

            // form the new attention as a product of the weights
            using var softMax = weights!.Softmax();
            using var combinedAttention = _lap.CreateMatrix(signal.Rows, encoderStates[0].ColumnCount, false);
            var backward = new List<(IMatrix<float> EncoderState, IMatrix<float> CombinedState)>();
            var index = 0;
            foreach (var (first, second) in softMax.AllColumnsAsReadOnly(false).Zip(encoderStates)) {
                // save the average weight across the batch for diagnostics
                var multiplyWeight = first.ReadOnlySegment.ApplyReadOnlySpan(x => x.Average());
                if(!String.IsNullOrWhiteSpace(Name))
                    context.SetData($"{Name}:{context.BatchSequence.SequenceIndex}:{index}", "self-attention", new SingleGraphData(multiplyWeight));

                using var stretched = _lap.CreateMatrixFromColumns(Enumerable.Repeat(first, (int)second.ColumnCount).ToArray());
                using var result = second.PointwiseMultiply(stretched);
                combinedAttention.AddInPlace(result);
                backward.Add((second, inputs[index++]));
            }
            combinedAttention.MultiplyInPlace(1f / index);

            // concatenate signal with combined attention
            var final = signal.GetMatrix().ConcatRight(combinedAttention);
            return (this, final.AsGraphData(), () => new Backpropagation(this, signal.Columns, backward));
        }

        public IFeedForward FeedForward => _layer;

        protected override (string Description, byte[] Data) GetInfo()
        {
            return ("SA", WriteData(WriteTo));
        }

        public override void WriteTo(BinaryWriter writer)
        {
            _layer.WriteTo(writer);
            _encoderName.WriteTo(writer);
            _decoderName.WriteTo(writer);
        }

        public override void ReadFrom(GraphFactory factory, BinaryReader reader)
        {
            _lap = factory.LinearAlgebraProvider;
            _layer ??= GenericActivator.CreateUninitialized<FeedForward>();
            _layer.ReadFrom(factory, reader);
            _encoderName = reader.ReadString();
            _decoderName = reader.ReadString();
        }
    }
}
