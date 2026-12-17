using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_28Validation
    {
        private static readonly string[] RuntimePackages =
        {
            "Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64",
            "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64",
            "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64"
        };

        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-28 Tests ---");
            _passed = 0;

            VerifyComponentExecutorCachesOk();
            VerifyComponentFixedUpdateFastPath();
            VerifyCoreCachesOk();
            VerifySensorExecutorAvoidsDuplicateOk();
            VerifyFrameNamesArePrecomputed();
            VerifySnapshotContractsArePreserved();
            VerifyRegistry();

            Console.WriteLine("Phase 164-28: " + _passed + " checks passed.\n");
        }

        private static void VerifyComponentExecutorCachesOk()
        {
            foreach (var package in RuntimePackages)
            {
                var root = ParseR2fuSource(Read(package + "/Runtime/Ros2ForUnity/Scripts/ROS2UnityComponent.cs"));
                var methods = root.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
                var ok = methods.Single(m => m.Identifier.ValueText == "Ok");
                var snapshot = methods.Single(m => m.Identifier.ValueText == "CaptureSnapshot");
                var shutdownNames = new[] { "MarkRuntimeShutdown", "StopExecutor", "TryDetachRuntimeState", "Shutdown" };
                var shutdownMethods = methods.Where(m => shutdownNames.Any(n => string.Equals(n, m.Identifier.ValueText, StringComparison.Ordinal))).ToArray();

                Check(root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                    .Any(f => f.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                        && f.Modifiers.Any(mod => mod.IsKind(SyntaxKind.VolatileKeyword))
                        && f.Declaration.Type.ToString() == "bool"
                        && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "cachedOk"
                            && v.Initializer != null
                            && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("false")))),
                    Label(package, "164-28A-1: ROS2UnityComponent owns a cached Ok flag"));
                Check(ok.DescendantNodes().OfType<BinaryExpressionSyntax>()
                          .Any(b => SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("initialized && cachedOk")))
                      && ok.DescendantNodes().OfType<ReturnStatementSyntax>()
                          .Any(r => r.Expression != null && r.Expression.IsKind(SyntaxKind.TrueLiteralExpression))
                      && ok.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                          .Any(a => SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("cachedOk = ros2forUnity.Ok()"))),
                    Label(package, "164-28A-2: ROS2UnityComponent.Ok uses cached runtime state in the steady path"));
                Check(snapshot.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                          .Any(a => SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("cachedOk = canRun")))
                      && snapshot.DescendantNodes().OfType<IfStatementSyntax>()
                          .Any(b => SyntaxFactory.AreEquivalent(b.Condition, SyntaxFactory.ParseExpression("!canRun"))),
                    Label(package, "164-28A-3: executor snapshot refreshes cached Ok state before a loop"));
                Check(shutdownMethods.SelectMany(m => m.DescendantNodes().OfType<AssignmentExpressionSyntax>())
                    .Any(a => SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("cachedOk = false"))),
                    Label(package, "164-28A-4: shutdown paths invalidate cached Ok state"));
            }
        }

        private static void VerifyComponentFixedUpdateFastPath()
        {
            foreach (var package in RuntimePackages)
            {
                var root = ParseR2fuSource(Read(package + "/Runtime/Ros2ForUnity/Scripts/ROS2UnityComponent.cs"));
                var methods = root.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
                var update = methods.Single(m => m.Identifier.ValueText == "Update");
                var startExecutor = methods.Single(m => m.Identifier.ValueText == "StartExecutor");
                var stopExecutors = methods.Where(m => m.Identifier.ValueText == "StopExecutor").ToArray();

                Check(update.DescendantNodes().OfType<IfStatementSyntax>()
                    .Any(b => SyntaxFactory.AreEquivalent(b.Condition, SyntaxFactory.ParseExpression("executor == null || executor.IsRunning"))),
                    Label(package, "164-28B-1: Update avoids restarting an already-running executor"));
                Check(update.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("StartExecutor()"))),
                    Label(package, "164-28B-2: Update starts the executor through the lifecycle boundary"));
                Check(startExecutor.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("executor.Start()"))),
                    Label(package, "164-28B-3: StartExecutor publishes the executor start"));
                Check(stopExecutors.SelectMany(m => m.DescendantNodes().OfType<InvocationExpressionSyntax>())
                    .Any(c => SyntaxFactory.AreEquivalent(c.Expression, SyntaxFactory.ParseExpression("executor.Stop"))),
                    Label(package, "164-28B-4: StopExecutor uses the bounded lifecycle stop"));
            }
        }

        private static void VerifyCoreCachesOk()
        {
            foreach (var package in RuntimePackages)
            {
                var root = ParseR2fuSource(Read(package + "/Runtime/Ros2ForUnity/Scripts/ROS2UnityCore.cs"));
                var methods = root.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
                var ok = methods.Single(m => m.Identifier.ValueText == "Ok");
                var snapshot = methods.Single(m => m.Identifier.ValueText == "CaptureSnapshot");

                Check(root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                    .Any(f => f.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                        && f.Declaration.Type.ToString() == "bool"
                        && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "cachedOk"
                            && v.Initializer != null
                            && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("false")))),
                    Label(package, "164-28C-1: ROS2UnityCore owns a cached Ok flag"));
                Check(ok.DescendantNodes().OfType<IfStatementSyntax>()
                          .Any(b => SyntaxFactory.AreEquivalent(b.Condition, SyntaxFactory.ParseExpression("cachedOk")))
                      && ok.DescendantNodes().OfType<ReturnStatementSyntax>()
                          .Any(r => r.Expression != null && r.Expression.IsKind(SyntaxKind.TrueLiteralExpression))
                      && ok.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                          .Any(a => SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("cachedOk = ros2forUnity.Ok()"))),
                    Label(package, "164-28C-2: ROS2UnityCore.Ok avoids repeated native Ok checks after a cached good tick"));
                Check(snapshot.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                          .Any(a => SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("cachedOk = canRun")))
                      && snapshot.DescendantNodes().OfType<IfStatementSyntax>()
                          .Any(b => SyntaxFactory.AreEquivalent(b.Condition, SyntaxFactory.ParseExpression("!canRun"))),
                    Label(package, "164-28C-3: ROS2UnityCore snapshot refreshes cached Ok state"));
            }
        }

        private static void VerifySensorExecutorAvoidsDuplicateOk()
        {
            foreach (var package in RuntimePackages)
            {
                var root = ParseR2fuSource(Read(package + "/Runtime/Ros2ForUnity/Scripts/Sensor.cs"));
                var methods = root.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
                var create = methods.Single(m => m.Identifier.ValueText == "CreateROSParticipants"
                    && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.OverrideKeyword)));
                var executor = methods.Single(m => m.Identifier.ValueText == "ExecutorThreadSensorPublishAction");

                Check(create.DescendantNodes().OfType<IfStatementSyntax>()
                    .Any(b => SyntaxFactory.AreEquivalent(b.Condition, SyntaxFactory.ParseExpression("!ros2Unity.Ok()"))),
                    Label(package, "164-28D-1: sensor creation still validates the ROS2 runtime before registering"));
                Check(executor.DescendantNodes().OfType<BinaryExpressionSyntax>()
                          .Any(b => SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("componentToUse != null && componentToUse.Ok()")))
                      && executor.DescendantNodes().OfType<InvocationExpressionSyntax>()
                          .Any(c => SyntaxFactory.AreEquivalent(c.Expression, SyntaxFactory.ParseExpression("ownershipToUse.Publisher.Publish"))),
                    Label(package, "164-28D-2: executor-thread sensor publish path validates the component before publishing"));
            }
        }

        private static void VerifyFrameNamesArePrecomputed()
        {
            foreach (var package in RuntimePackages)
            {
                var root = ParseR2fuSource(Read(package + "/Runtime/Ros2ForUnity/Scripts/Sensor.cs"));
                var create = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Single(m => m.Identifier.ValueText == "CreateROSParticipants"
                        && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.OverrideKeyword)));
                var frameName = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Single(m => m.Identifier.ValueText == "frameName"
                        && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.OverrideKeyword)));

                Check(create.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                    .Any(a => SyntaxFactory.AreEquivalent(
                        a,
                        SyntaxFactory.ParseExpression("cachedFrameName = String.IsNullOrEmpty(ownerAgentName) ? frameID : ownerAgentName + \"/\" + frameID"))),
                    Label(package, "164-28E-1: sensor frame names are cached when ROS participants are created"));
                Check(frameName.DescendantNodes().OfType<InvocationExpressionSyntax>()
                          .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("String.Equals(cachedOwnerAgentName, ownerAgentName, StringComparison.Ordinal)")))
                      && frameName.DescendantNodes().OfType<InvocationExpressionSyntax>()
                          .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("String.Equals(cachedFrameID, frameID, StringComparison.Ordinal)"))),
                    Label(package, "164-28E-2: frameName refreshes its cache when owner or frame identity changes"));
            }
        }

        private static void VerifySnapshotContractsArePreserved()
        {
            foreach (var package in RuntimePackages)
            {
                foreach (var owner in new[] { "ROS2UnityComponent", "ROS2UnityCore" })
                {
                    var root = ParseR2fuSource(Read(package + "/Runtime/Ros2ForUnity/Scripts/" + owner + ".cs"));
                    var capture = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                        .Single(m => m.Identifier.ValueText == "CaptureSnapshot");
                    Check(capture.DescendantNodes().OfType<BinaryExpressionSyntax>()
                              .Any(b => SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("snapshotVersion != collectionVersion")))
                          && capture.DescendantNodes().OfType<InvocationExpressionSyntax>()
                              .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("executableActions.ToArray()")))
                          && capture.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                              .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("new List<INode>(ros2csNodes)")))
                          && capture.DescendantNodes().OfType<ReturnStatementSyntax>()
                              .Any(r => SyntaxFactory.AreEquivalent(r.Expression, SyntaxFactory.ParseExpression("cachedSnapshot"))),
                        Label(package, "164-28F-1: " + owner + " retains versioned action and node snapshots"));
                    var hasUnregisterNote = root.DescendantTrivia().Any(trivia => HasWordSequence(trivia.ToString(), "may", "run", "once", "more"));
                    Check(hasUnregisterNote,
                        Label(package, "164-28F-2: " + owner + " documents unregister semantics for an in-flight snapshot"));
                }
            }
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var project = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            Check(registry.Contains("\"--phase164-28\"", StringComparison.Ordinal), "164-28G-1: validation registry exposes Phase164-28");
            Check(project.Contains("Phase164_28Validation.cs", StringComparison.Ordinal), "164-28G-2: runtime validation project compiles Phase164-28");
        }

        private static SyntaxNode ParseR2fuSource(string source)
            => CSharpSyntaxTree.ParseText(
                source,
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_EDITOR", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY")).GetRoot();

        private static bool HasWordSequence(string text, params string[] expectedWords)
        {
            var words = text.Split(
                new[] { ' ', '\t', '\r', '\n', '/', '*', '.', ',', ';', ':', '(', ')' },
                StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i <= words.Length - expectedWords.Length; i++)
            {
                var match = true;
                for (var j = 0; j < expectedWords.Length; j++)
                {
                    if (!string.Equals(words[i + j], expectedWords[j], StringComparison.Ordinal))
                    {
                        match = false;
                        break;
                    }
                }
                if (match)
                    return true;
            }

            return false;
        }

        private static string Label(string package, string label)
            => label + " (" + package.Substring(package.LastIndexOf('.') + 1) + ")";

        private static string Read(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
