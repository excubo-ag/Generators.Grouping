using Excubo.Generators.Grouping;
using FluentAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Xunit;

namespace Tests_ApiGroupGenerator
{
    public class IncrementalCachingTests
    {
        private static MetadataReference[] DefaultReferences => new[]
        {
            MetadataReference.CreateFromFile(typeof(Binder).GetTypeInfo().Assembly.Location),
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Attribute).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(ValueTask).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(IAsyncEnumerable<>).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(ConcurrentBag<>).Assembly.Location),
            MetadataReference.CreateFromFile(Assembly.Load("netstandard").Location),
            MetadataReference.CreateFromFile(Assembly.Load("System.Runtime").Location),
        };

        private static GeneratorDriver CreateTrackingDriver()
        {
            return CSharpGeneratorDriver.Create(
                generators: new[] { new GroupingGenerator().AsSourceGenerator() },
                driverOptions: new GeneratorDriverOptions(
                    disabledOutputs: IncrementalGeneratorOutputKind.None,
                    trackIncrementalGeneratorSteps: true));
        }

        [Fact]
        public void GroupingGenerator_CachesOutputs_WhenMethodBodiesOrUnrelatedCodeChange_AndCachesGroupWhenNewMethodAdded()
        {
            var containerTree1 = CSharpSyntaxTree.ParseText(@"
using Excubo.Generators.Grouping;

namespace IncrementalGrouping
{
    public partial class Container
    {
        public partial struct GGroup { }

        [Group(typeof(GGroup))]
        public int Add(int a, int b)
        {
            return a + b;
        }
    }
}");
            var otherTree1 = CSharpSyntaxTree.ParseText(@"
namespace IncrementalGrouping
{
    public class Consumer
    {
        public int Run() => 1;
    }
}");
            var compilation1 = CSharpCompilation.Create(
                "compilation",
                new[] { containerTree1, otherTree1 },
                DefaultReferences,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            var driver = CreateTrackingDriver();
            driver = driver.RunGenerators(compilation1);

            var firstRun = driver.GetRunResult().Results.Single();
            firstRun.GeneratedSources.Should().HaveCount(3); // GroupAttribute.cs, group, and Add method

            // Edit 1: Modify unrelated file -> all output steps must be Cached or Unchanged.
            var otherTree2 = CSharpSyntaxTree.ParseText(@"
namespace IncrementalGrouping
{
    public class Consumer
    {
        public int Run() => 2;
    }
}");
            var compilation2 = compilation1.ReplaceSyntaxTree(otherTree1, otherTree2);
            driver = driver.RunGenerators(compilation2);

            var secondRunOutputs = driver.GetRunResult().Results.Single()
                .TrackedOutputSteps.Values
                .SelectMany(static steps => steps)
                .SelectMany(static step => step.Outputs)
                .ToList();
            secondRunOutputs.Should().NotBeEmpty();
            secondRunOutputs.Should().OnlyContain(static o =>
                o.Reason == IncrementalStepRunReason.Cached || o.Reason == IncrementalStepRunReason.Unchanged);

            // Edit 2: Modify Add method body without changing signature or comments -> all output steps must be Cached or Unchanged.
            var containerTree2 = CSharpSyntaxTree.ParseText(@"
using Excubo.Generators.Grouping;

namespace IncrementalGrouping
{
    public partial class Container
    {
        public partial struct GGroup { }

        [Group(typeof(GGroup))]
        public int Add(int a, int b)
        {
            var sum = a + b;
            return sum * 1;
        }
    }
}");
            var compilation3 = compilation2.ReplaceSyntaxTree(containerTree1, containerTree2);
            driver = driver.RunGenerators(compilation3);

            var thirdRunOutputs = driver.GetRunResult().Results.Single()
                .TrackedOutputSteps.Values
                .SelectMany(static steps => steps)
                .SelectMany(static step => step.Outputs)
                .ToList();
            thirdRunOutputs.Should().NotBeEmpty();
            thirdRunOutputs.Should().OnlyContain(static o =>
                o.Reason == IncrementalStepRunReason.Cached || o.Reason == IncrementalStepRunReason.Unchanged);

            // Edit 3: Add a second method in the same GGroup -> only the new method output is New; GroupAttribute, GGroup, and Add remain Cached!
            var containerTree3 = CSharpSyntaxTree.ParseText(@"
using Excubo.Generators.Grouping;

namespace IncrementalGrouping
{
    public partial class Container
    {
        public partial struct GGroup { }

        [Group(typeof(GGroup))]
        public int Add(int a, int b)
        {
            var sum = a + b;
            return sum * 1;
        }

        [Group(typeof(GGroup))]
        public int Multiply(int a, int b) => a * b;
    }
}");
            var compilation4 = compilation3.ReplaceSyntaxTree(containerTree2, containerTree3);
            driver = driver.RunGenerators(compilation4);

            var fourthResult = driver.GetRunResult().Results.Single();
            fourthResult.GeneratedSources.Should().HaveCount(4);

            var fourthRunOutputs = fourthResult
                .TrackedOutputSteps.Values
                .SelectMany(static steps => steps)
                .SelectMany(static step => step.Outputs)
                .ToList();
            // TrackedOutputSteps tracks RegisterSourceOutput items (GGroup, Add, Multiply); GroupAttribute.cs comes from RegisterPostInitializationOutput.
            fourthRunOutputs.Should().HaveCount(3);
            fourthRunOutputs.Count(static o => o.Reason == IncrementalStepRunReason.New).Should().Be(1);
            fourthRunOutputs.Count(static o => o.Reason == IncrementalStepRunReason.Cached).Should().Be(2);
        }
    }
}
