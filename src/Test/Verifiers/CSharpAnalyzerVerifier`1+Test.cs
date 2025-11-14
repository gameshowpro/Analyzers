using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;

namespace GameShowPro.Analyzers.Test.Verifiers;

public static partial class CSharpAnalyzerVerifier<TAnalyzer>
    where TAnalyzer : DiagnosticAnalyzer, new()
{
    public class Test : CSharpAnalyzerTest<TAnalyzer, DefaultVerifier>
    {
        public Test()
        {
            SolutionTransforms.Add((solution, projectId) =>
            {
                CompilationOptions compilationOptions = solution.GetProject(projectId).CompilationOptions;
                compilationOptions = compilationOptions.WithSpecificDiagnosticOptions(
                    compilationOptions.SpecificDiagnosticOptions.SetItems(CSharpVerifierHelper.NullableWarnings));
                solution = solution.WithProjectCompilationOptions(projectId, compilationOptions);

                // Set C# language version to Preview to support field keyword (C# 13.0+)
                ParseOptions parseOptions = solution.GetProject(projectId).ParseOptions;
                if (parseOptions is CSharpParseOptions csharpParseOptions)
                {
                    solution = solution.WithProjectParseOptions(projectId,
                        csharpParseOptions.WithLanguageVersion(LanguageVersion.Preview));
                }

                return solution;
            });
        }
    }
}
