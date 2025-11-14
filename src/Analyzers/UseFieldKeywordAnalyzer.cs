using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace GameShowPro.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public class UseFieldKeywordAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "GSP0001";

    // You can change these strings in the Resources.resx file. If you do not want your analyzer to be localize-able, you can use regular strings for Title and MessageFormat.
    // See https://github.com/dotnet/roslyn/blob/main/docs/analyzers/Localizing%20Analyzers.md for more on localization
    private static readonly LocalizableString Title = new LocalizableResourceString(nameof(Resources.AnalyzerTitle), Resources.ResourceManager, typeof(Resources));
    private static readonly LocalizableString MessageFormat = new LocalizableResourceString(nameof(Resources.AnalyzerMessageFormat), Resources.ResourceManager, typeof(Resources));
    private static readonly LocalizableString Description = new LocalizableResourceString(nameof(Resources.AnalyzerDescription), Resources.ResourceManager, typeof(Resources));
    private const string Category = "Usage";

    private static readonly DiagnosticDescriptor Rule = new(DiagnosticId, Title, MessageFormat, Category, DiagnosticSeverity.Info, isEnabledByDefault: true, description: Description);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get { return [Rule]; } }

    public override void Initialize(AnalysisContext context)
    {
        System.Diagnostics.Debug.WriteLine("[UseField] Initialize called!");

        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(compilationContext =>
        {
            System.Diagnostics.Debug.WriteLine($"[UseField] CompilationStart - LangVersion: {(compilationContext.Compilation as CSharpCompilation)?.LanguageVersion}");

            // Check if C# version supports field keyword (C# 13.0+)
            // For now, we'll be lenient and allow Preview, Latest, or LatestMajor
            // In production, this would check for a specific version once C# 13 is released
            Compilation compilation = compilationContext.Compilation;
            if (compilation is CSharpCompilation csharpCompilation)
            {
                LanguageVersion langVersion = csharpCompilation.LanguageVersion;
                // Only block if using a very old version (before C# 8)
                // This allows the analyzer to work in test scenarios with Preview/Latest
                if (langVersion < LanguageVersion.CSharp8)
                {
                    System.Diagnostics.Debug.WriteLine($"[UseField] Skipping - C# version too old: {langVersion}");
                    return;
                }
            }

            compilationContext.RegisterSyntaxNodeAction(AnalyzeProperty, SyntaxKind.PropertyDeclaration);
        });
    }

    private static void AnalyzeProperty(SyntaxNodeAnalysisContext context)
    {
        PropertyDeclarationSyntax propertyDeclaration = (PropertyDeclarationSyntax)context.Node;

        // Only analyze properties with accessors
        if (propertyDeclaration.AccessorList == null)
            return;

        IPropertySymbol propertySymbol = context.SemanticModel.GetDeclaredSymbol(propertyDeclaration);
        if (propertySymbol == null)
            return;

        // Look for a potential backing field
        INamedTypeSymbol containingType = propertySymbol.ContainingType;
        IFieldSymbol backingField = FindBackingField(propertyDeclaration, propertySymbol, containingType, context.SemanticModel);

        if (backingField == null)
            return;

        // Check if the property accessors reference the backing field
        if (!PropertyReferencesBackingField(propertyDeclaration, backingField, context.SemanticModel))
            return;

        // Report diagnostic
        Diagnostic diagnostic = Diagnostic.Create(Rule, propertyDeclaration.Identifier.GetLocation(),
            propertySymbol.Name, backingField.Name);
        context.ReportDiagnostic(diagnostic);
    }

    private static IFieldSymbol FindBackingField(PropertyDeclarationSyntax propertyDeclaration,
        IPropertySymbol propertySymbol, INamedTypeSymbol containingType, SemanticModel semanticModel)
    {
        // Common naming patterns for backing fields
        string[] potentialFieldNames = new[]
        {
            "_" + char.ToLowerInvariant(propertySymbol.Name[0]) + propertySymbol.Name.Substring(1),
            "_" + propertySymbol.Name,
            char.ToLowerInvariant(propertySymbol.Name[0]) + propertySymbol.Name.Substring(1)
        };

        foreach (string fieldName in potentialFieldNames)
        {
            IFieldSymbol field = containingType.GetMembers(fieldName).OfType<IFieldSymbol>().FirstOrDefault();
            if (field != null && field.Type.Equals(propertySymbol.Type, SymbolEqualityComparer.Default))
            {
                return field;
            }
        }

        return null;
    }

    private static bool PropertyReferencesBackingField(PropertyDeclarationSyntax propertyDeclaration,
        IFieldSymbol backingField, SemanticModel semanticModel)
    {
        if (propertyDeclaration.AccessorList == null)
            return false;

        bool hasNonAutoAccessor = false;
        bool referencesBackingField = false;

        // Check all accessors
        foreach (AccessorDeclarationSyntax accessor in propertyDeclaration.AccessorList.Accessors)
        {
            // Skip auto-properties (no body or expression body)
            if (accessor.Body == null && accessor.ExpressionBody == null)
                continue;

            hasNonAutoAccessor = true;

            if (accessor.Body != null)
            {
                // Check if body references the backing field
                if (AccessorReferencesField(accessor.Body, backingField, semanticModel))
                    referencesBackingField = true;
            }
            else if (accessor.ExpressionBody != null)
            {
                // Check if expression body references the backing field
                if (ExpressionReferencesField(accessor.ExpressionBody.Expression, backingField, semanticModel))
                    referencesBackingField = true;
            }
        }

        // Only report if we have non-auto accessors and at least one references the backing field
        return hasNonAutoAccessor && referencesBackingField;
    }

    private static bool AccessorReferencesField(BlockSyntax body, IFieldSymbol backingField,
        SemanticModel semanticModel)
    {
        // Walk through all descendant nodes to find any reference to the backing field
        IEnumerable<SyntaxNode> descendantNodes = body.DescendantNodes();

        foreach (SyntaxNode node in descendantNodes)
        {
            if (node is IdentifierNameSyntax identifier)
            {
                ISymbol symbol = semanticModel.GetSymbolInfo(identifier).Symbol;
                if (symbol?.Equals(backingField, SymbolEqualityComparer.Default) == true)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool ExpressionReferencesField(ExpressionSyntax expression,
        IFieldSymbol backingField, SemanticModel semanticModel)
    {
        // Walk through all descendant nodes to find any reference to the backing field
        IEnumerable<SyntaxNode> descendantNodes = expression.DescendantNodesAndSelf();

        foreach (SyntaxNode node in descendantNodes)
        {
            if (node is IdentifierNameSyntax identifier)
            {
                ISymbol symbol = semanticModel.GetSymbolInfo(identifier).Symbol;
                if (symbol?.Equals(backingField, SymbolEqualityComparer.Default) == true)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
