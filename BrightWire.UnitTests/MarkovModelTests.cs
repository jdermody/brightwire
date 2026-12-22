using System.Linq;
using BrightData.UnitTests.Helper;
using AwesomeAssertions;
using Xunit;

namespace BrightWire.UnitTests
{
    public class MarkovModelTests : CpuBase
    {
        [Fact]
        public void TestMarkovModel2Transitions()
        {
            var trainer = _context.CreateMarkovTrainer2<char>(' ');
            trainer.Add(['a', 'b', 'c']);
            var model = trainer.Build();

            model.Observations.Length.Should().Be(4);

            var dictionary = model.AsDictionary;
            var start = dictionary.GetTransitions(' ', ' ');
            start.Should().NotBeNull();
            start!.Single().NextState.Should().Be('a');
            start.Single().Probability.Should().Be(1.0);

            dictionary.GetTransitions(' ', 'a')!.Single().NextState.Should().Be('b');
            dictionary.GetTransitions('a', 'b')!.Single().NextState.Should().Be('c');
            // the sequence terminates with a transition back to the empty marker
            dictionary.GetTransitions('b', 'c')!.Single().NextState.Should().Be(' ');

            // unknown states have no transitions
            dictionary.GetTransitions('x', 'y').Should().BeNull();
        }

        [Fact]
        public void TestMarkovModel2Probabilities()
        {
            var trainer = _context.CreateMarkovTrainer2<char>(' ');
            trainer.Add(['a', 'b', 'c']);
            trainer.Add(['a', 'b', 'd']);
            var model = trainer.Build();

            var dictionary = model.AsDictionary;
            // the shared prefix produces a single transition
            dictionary.GetTransitions(' ', 'a')!.Single().NextState.Should().Be('b');

            // the divergent branch splits the probability evenly
            var branch = dictionary.GetTransitions('a', 'b');
            branch!.Length.Should().Be(2);
            double total = 0;
            foreach (var transition in branch) {
                // Probability is a double - assigning it to a double verifies the type
                double probability = transition.Probability;
                probability.Should().BeApproximately(0.5, 1e-12);
                total += probability;
            }
            total.Should().BeApproximately(1.0, 1e-12);
        }

        [Fact]
        public void TestMarkovModel2EmptySequence()
        {
            var trainer = _context.CreateMarkovTrainer2<char>(' ');
            trainer.Add([]);
            var model = trainer.Build();
            model.Observations.Length.Should().Be(0);
        }

        [Fact]
        public void TestMarkovModel2SingleItem()
        {
            var trainer = _context.CreateMarkovTrainer2<char>(' ');
            trainer.Add(['a']);
            var model = trainer.Build();

            // one observation for the item itself and one terminating transition
            model.Observations.Length.Should().Be(2);
            var dictionary = model.AsDictionary;
            dictionary.GetTransitions(' ', ' ')!.Single().NextState.Should().Be('a');
            dictionary.GetTransitions(' ', 'a')!.Single().NextState.Should().Be(' ');
        }
        [Fact]
        public void TestMarkovModel2MinObservations()
        {
            var trainer = _context.CreateMarkovTrainer2<char>(' ', 2);
            trainer.Add(['a', 'b', 'c']);
            trainer.Add(['a', 'b', 'd']);
            var model = trainer.Build();

            var dictionary = model.AsDictionary;
            // (' ', 'a') was observed twice and survives the threshold
            dictionary.GetTransitions(' ', 'a')!.Single().NextState.Should().Be('b');
            // ('a', 'b') transitions to 'c' and 'd' once each - below the threshold, so dropped
            dictionary.GetTransitions('a', 'b').Should().BeNull();
        }

        [Fact]
        public void TestMarkovModel3Transitions()
        {
            var trainer = _context.CreateMarkovTrainer3<char>(' ');
            trainer.Add(['a', 'b', 'c', 'd']);
            var model = trainer.Build();

            model.Observations.Length.Should().Be(5);

            var dictionary = model.AsDictionary;
            dictionary.GetTransitions(' ', ' ', ' ')!.Single().NextState.Should().Be('a');
            dictionary.GetTransitions(' ', ' ', 'a')!.Single().NextState.Should().Be('b');
            dictionary.GetTransitions(' ', 'a', 'b')!.Single().NextState.Should().Be('c');
            dictionary.GetTransitions('a', 'b', 'c')!.Single().NextState.Should().Be('d');
            dictionary.GetTransitions('b', 'c', 'd')!.Single().NextState.Should().Be(' ');
            dictionary.GetTransitions('x', 'y', 'z').Should().BeNull();
        }

        [Fact]
        public void TestMarkovModel3Probabilities()
        {
            var trainer = _context.CreateMarkovTrainer3<char>(' ');
            trainer.Add(['a', 'b', 'c', 'd']);
            trainer.Add(['a', 'b', 'c', 'e']);
            var model = trainer.Build();

            var branch = model.AsDictionary.GetTransitions('a', 'b', 'c');
            branch!.Length.Should().Be(2);
            double total = 0;
            foreach (var transition in branch) {
                double probability = transition.Probability;
                probability.Should().BeApproximately(0.5, 1e-12);
                total += probability;
            }
            total.Should().BeApproximately(1.0, 1e-12);
        }

        [Fact]
        public void TestMarkovModel2ObservationEquality()
        {
            var trainer = _context.CreateMarkovTrainer2<char>(' ');
            trainer.Add(['a', 'b']);
            trainer.Add(['b', 'a']);
            var model = trainer.Build();
            var dictionary = model.AsDictionary;

            // ('a','b') and ('b','a') are distinct observations that must not be confused
            dictionary.GetTransitions('a', 'b')!.Single().NextState.Should().Be(' ');
            dictionary.GetTransitions('b', 'a')!.Single().NextState.Should().Be(' ');

            var ab = model.Observations.Single(o => o.Item1 == 'a' && o.Item2 == 'b');
            var ba = model.Observations.Single(o => o.Item1 == 'b' && o.Item2 == 'a');
            ab.Equals(ba).Should().BeFalse();
            // HashCode.Combine is order sensitive, unlike the previous XOR based hash
            ab.GetHashCode().Should().NotBe(ba.GetHashCode());
        }

        [Fact]
        public void TestMarkovModel3ObservationEquality()
        {
            var trainer = _context.CreateMarkovTrainer3<char>(' ');
            trainer.Add(['a', 'b', 'c']);
            trainer.Add(['c', 'b', 'a']);
            var model = trainer.Build();
            var dictionary = model.AsDictionary;

            dictionary.GetTransitions('a', 'b', 'c')!.Single().NextState.Should().Be(' ');
            dictionary.GetTransitions('c', 'b', 'a')!.Single().NextState.Should().Be(' ');

            var abc = model.Observations.Single(o => o.Item1 == 'a' && o.Item2 == 'b' && o.Item3 == 'c');
            var cba = model.Observations.Single(o => o.Item1 == 'c' && o.Item2 == 'b' && o.Item3 == 'a');
            abc.Equals(cba).Should().BeFalse();
            abc.GetHashCode().Should().NotBe(cba.GetHashCode());
        }
    }
}