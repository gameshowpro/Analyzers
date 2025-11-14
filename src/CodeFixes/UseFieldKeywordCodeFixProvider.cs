using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace GameShowPro.Analyzers.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(UseFieldKeywordCodeFixProvider)), Shared]
public class UseFieldKeywordCodeFixProvider : CodeFixProvider
{
    public sealed override ImmutableArray<string> FixableDiagnosticIds
    {
        get { return [UseFieldKeywordAnalyzer.DiagnosticId]; }
    }

    public sealed override FixAllProvider GetFixAllProvider()
    {
        return WellKnownFixAllProviders.BatchFixer;
    }

    public sealed override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        SyntaxNode root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);

        Diagnostic diagnostic = context.Diagnostics.First();
        TextSpan diagnosticSpan = diagnostic.Location.SourceSpan;

        // Find the property declaration identified by the diagnostic
        PropertyDeclarationSyntax propertyDeclaration = root.FindToken(diagnosticSpan.Start).Parent.AncestorsAndSelf().OfType<PropertyDeclarationSyntax>().First();

        // Register a code action that will invoke the fix
        context.RegisterCodeFix(
            CodeAction.Create(
                title: CodeFixResources.CodeFixTitle,
                createChangedSolution: c => ConvertToFieldKeywordAsync(context.Document, propertyDeclaration, c),
                equivalenceKey: nameof(CodeFixResources.CodeFixTitle)),
            diagnostic);
    }

    private async Task<Solution> ConvertToFieldKeywordAsync(Document document, PropertyDeclarationSyntax propertyDeclaration, CancellationToken cancellationToken)
    {
        SemanticModel semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        IPropertySymbol propertySymbol = semanticModel.GetDeclaredSymbol(propertyDeclaration, cancellationToken);
        
        if (propertySymbol == null)
            return document.Project.Solution;

        INamedTypeSymbol containingType = propertySymbol.ContainingType;
        IFieldSymbol backingField = FindBackingField(propertyDeclaration, propertySymbol, containingType, semanticModel);
        
        if (backingField == null)
            return document.Project.Solution;

        SyntaxNode root = await document.GetSyntaxRootAsync(cancellationToken);

        // Find the field declaration
        FieldDeclarationSyntax fieldDeclarationNode = root.DescendantNodes()
            .OfType<FieldDeclarationSyntax>()
            .FirstOrDefault(f => f.Declaration.Variables.Any(v => v.Identifier.Text == backingField.Name));
        
        if (fieldDeclarationNode == null)
            return document.Project.Solution;

        // Get the field initializer value if any
        ExpressionSyntax fieldInitializer = GetFieldInitializer(fieldDeclarationNode, backingField);

        // Step 1: Convert property accessors to use 'field' keyword
        PropertyDeclarationSyntax newProperty = ConvertPropertyToUseFieldKeyword(propertyDeclaration, fieldInitializer);

        // Step 2: Replace all other references to the backing field with the property name
        // (excluding the property accessors which we just converted)
        root = await ReplaceFieldReferencesInDocument(
            root, 
            semanticModel,
            backingField, 
            propertySymbol.Name, 
            propertyDeclaration,
            cancellationToken);
        
        // Step 3: In the updated root, find the property and field again
        propertyDeclaration = root.DescendantNodes()
            .OfType<PropertyDeclarationSyntax>()
            .FirstOrDefault(p => p.Identifier.Text == propertySymbol.Name);
        
        if (propertyDeclaration == null)
            return document.Project.Solution;
            
        fieldDeclarationNode = root.DescendantNodes()
            .OfType<FieldDeclarationSyntax>()
            .FirstOrDefault(f => f.Declaration.Variables.Any(v => v.Identifier.Text == backingField.Name));

        // Step 4: Replace property, preserve comments/blank lines, then remove field
        root = root.ReplaceNode(propertyDeclaration, newProperty);
        
        if (fieldDeclarationNode != null)
        {
            // Check field's leading trivia BEFORE manipulating tree
            SyntaxTriviaList fieldLeadingTrivia = fieldDeclarationNode.GetLeadingTrivia();
            bool hasBlankLineBefore = false;
            List<string> commentsToPreserve = [];
            bool propertyHasAttributes = newProperty.AttributeLists.Count > 0;
            
            for (int i = 0; i < fieldLeadingTrivia.Count - 1; i++) // -1 to skip final indent
            {
                if (fieldLeadingTrivia[i].IsKind(SyntaxKind.EndOfLineTrivia) && 
                    (i == 0 || fieldLeadingTrivia[i - 1].IsKind(SyntaxKind.EndOfLineTrivia)))
                {
                    hasBlankLineBefore = true;
                }
                else if (fieldLeadingTrivia[i].IsKind(SyntaxKind.SingleLineCommentTrivia))
                {
                    commentsToPreserve.Add(fieldLeadingTrivia[i].ToString());
                }
            }
            
            // Find the field again in the updated root
            fieldDeclarationNode = root.DescendantNodes()
                .OfType<FieldDeclarationSyntax>()
                .FirstOrDefault(f => f.Declaration.Variables.Any(v => v.Identifier.Text == backingField.Name));
                
            if (fieldDeclarationNode != null)
            {
                if (fieldDeclarationNode.Declaration.Variables.Count == 1)
                {
                    // Remove one trailing newline first
                    SyntaxTriviaList trailingTrivia = fieldDeclarationNode.GetTrailingTrivia();
                    
                    if (trailingTrivia.Count > 0 && trailingTrivia[0].IsKind(SyntaxKind.EndOfLineTrivia))
                    {
                        FieldDeclarationSyntax fieldWithoutNewline = fieldDeclarationNode.WithTrailingTrivia(trailingTrivia.Skip(1));
                        root = root.ReplaceNode(fieldDeclarationNode, fieldWithoutNewline);
                        
                        fieldDeclarationNode = root.DescendantNodes()
                            .OfType<FieldDeclarationSyntax>()
                            .FirstOrDefault(f => f.Declaration.Variables.Any(v => v.Identifier.Text == backingField.Name));
                    }
                    
                    if (fieldDeclarationNode != null)
                    {
                        // Remove keeping leading trivia (blank lines, comments) which transfers them to the next node
                        root = root.RemoveNode(fieldDeclarationNode, SyntaxRemoveOptions.KeepNoTrivia);
                    }
                    
                    // Add back blank line and/or comments if needed
                    if (hasBlankLineBefore && (commentsToPreserve.Count > 0 || propertyHasAttributes))
                    {
                        PropertyDeclarationSyntax currentProperty = root.DescendantNodes()
                            .OfType<PropertyDeclarationSyntax>()
                            .FirstOrDefault(p => p.Identifier.Text == propertySymbol.Name);
                        
                        if (currentProperty != null)
                        {
                            SyntaxTriviaList propLeading = currentProperty.GetLeadingTrivia();
                            List<SyntaxTrivia> newLeading =
                            [
                                // Add blank line (comments/attributes consume the natural blank line)
                                SyntaxFactory.CarriageReturnLineFeed,
                            ];
                            
                            foreach (string comment in commentsToPreserve)
                            {
                                // Add indent
                                if (propLeading.Count > 0 && propLeading[propLeading.Count - 1].IsKind(SyntaxKind.WhitespaceTrivia))
                                {
                                    newLeading.Add(propLeading[propLeading.Count - 1]);
                                }
                                newLeading.Add(SyntaxFactory.Comment(comment));
                                // Don't add newline after comment - field removal creates natural blank line
                            }
                            
                            newLeading.AddRange(propLeading);
                            PropertyDeclarationSyntax updatedProperty = currentProperty.WithLeadingTrivia(newLeading);
                            root = root.ReplaceNode(currentProperty, updatedProperty);
                        }
                    }
                    else if (commentsToPreserve.Count > 0)
                    {
                        // Just comments, no blank line before
                        PropertyDeclarationSyntax currentProperty = root.DescendantNodes()
                            .OfType<PropertyDeclarationSyntax>()
                            .FirstOrDefault(p => p.Identifier.Text == propertySymbol.Name);
                        
                        if (currentProperty != null)
                        {
                            SyntaxTriviaList propLeading = currentProperty.GetLeadingTrivia();
                            List<SyntaxTrivia> newLeading = [];
                            
                            foreach (string comment in commentsToPreserve)
                            {
                                if (propLeading.Count > 0 && propLeading[propLeading.Count - 1].IsKind(SyntaxKind.WhitespaceTrivia))
                                {
                                    newLeading.Add(propLeading[propLeading.Count - 1]);
                                }
                                newLeading.Add(SyntaxFactory.Comment(comment));
                                // Don't add newline after comment - field removal creates natural blank line
                            }
                            
                            newLeading.AddRange(propLeading);
                            PropertyDeclarationSyntax updatedProperty = currentProperty.WithLeadingTrivia(newLeading);
                            root = root.ReplaceNode(currentProperty, updatedProperty);
                        }
                    }
                    else if (hasBlankLineBefore && !propertyHasAttributes)
                    {
                        // Blank line before field but no attributes/comments
                        // The field's LEADING blank line is lost with KeepNoTrivia, but TRAILING blank line remains
                        // So we need to add back the leading one ONLY
                        PropertyDeclarationSyntax currentProperty = root.DescendantNodes()
                            .OfType<PropertyDeclarationSyntax>()
                            .FirstOrDefault(p => p.Identifier.Text == propertySymbol.Name);
                        
                        if (currentProperty != null)
                        {
                            SyntaxTriviaList propLeading = currentProperty.GetLeadingTrivia();
                            
                            // Check if there's already a blank line naturally (from field's trailing trivia)
                            bool alreadyHasBlankLine = false;
                            for (int i = 0; i < propLeading.Count - 1; i++)
                            {
                                if (propLeading[i].IsKind(SyntaxKind.EndOfLineTrivia) &&
                                    (i == 0 || propLeading[i - 1].IsKind(SyntaxKind.EndOfLineTrivia)))
                                {
                                    alreadyHasBlankLine = true;
                                    break;
                                }
                            }
                            
                            // Only add if not already there
                            if (!alreadyHasBlankLine)
                            {
                                List<SyntaxTrivia> newLeading = [SyntaxFactory.CarriageReturnLineFeed, .. propLeading];

                                PropertyDeclarationSyntax updatedProperty = currentProperty.WithLeadingTrivia(newLeading);
                                root = root.ReplaceNode(currentProperty, updatedProperty);
                            }
                        }
                    }
                    // Note: If hasBlankLineBefore but no comments/attributes, the blank line is naturally preserved
                    // when we remove the field line, so no action needed
                }
                else
                {
                    VariableDeclaratorSyntax variableToRemove = fieldDeclarationNode.Declaration.Variables
                        .First(v => v.Identifier.Text == backingField.Name);
                    root = root.RemoveNode(variableToRemove, SyntaxRemoveOptions.KeepExteriorTrivia);
                }
            }
        }

        return document.WithSyntaxRoot(root).Project.Solution;
    }

    private IFieldSymbol FindBackingField(PropertyDeclarationSyntax propertyDeclaration, 
        IPropertySymbol propertySymbol, INamedTypeSymbol containingType, SemanticModel semanticModel)
    {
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

    private ExpressionSyntax GetFieldInitializer(FieldDeclarationSyntax fieldDeclaration, IFieldSymbol fieldSymbol)
    {
        VariableDeclaratorSyntax variable = fieldDeclaration.Declaration.Variables
            .FirstOrDefault(v => v.Identifier.Text == fieldSymbol.Name);
        
        return variable?.Initializer?.Value;
    }

    private class BackingFieldToFieldKeywordRewriter : CSharpSyntaxRewriter
    {
        private readonly string _backingFieldName;

        public BackingFieldToFieldKeywordRewriter(string backingFieldName)
        {
            _backingFieldName = backingFieldName;
        }

        public override SyntaxNode VisitIdentifierName(IdentifierNameSyntax node)
        {
            if (node.Identifier.Text == _backingFieldName)
            {
                // Replace with 'field' keyword (FieldExpressionSyntax)
                return SyntaxFactory.FieldExpression(SyntaxFactory.Token(SyntaxKind.FieldKeyword))
                    .WithLeadingTrivia(node.GetLeadingTrivia())
                    .WithTrailingTrivia(node.GetTrailingTrivia());
            }
            return base.VisitIdentifierName(node);
        }
    }

    private PropertyDeclarationSyntax ConvertPropertyToUseFieldKeyword(PropertyDeclarationSyntax propertyDeclaration, ExpressionSyntax fieldInitializer)
    {
        // We need to find the backing field name from the property's accessors
        string backingFieldName = FindBackingFieldNameInAccessors(propertyDeclaration);
        if (string.IsNullOrEmpty(backingFieldName))
            return propertyDeclaration;

        List<AccessorDeclarationSyntax> newAccessors = [];
        var rewriter = new BackingFieldToFieldKeywordRewriter(backingFieldName);

        foreach (AccessorDeclarationSyntax accessor in propertyDeclaration.AccessorList.Accessors)
        {
            AccessorDeclarationSyntax newAccessor = (AccessorDeclarationSyntax)rewriter.Visit(accessor);
            newAccessors.Add(newAccessor);
        }

        // Preserve the original accessor list's formatting by using WithAccessors instead of creating new AccessorList
        AccessorListSyntax newAccessorList = propertyDeclaration.AccessorList.WithAccessors(SyntaxFactory.List(newAccessors));
        PropertyDeclarationSyntax newProperty = propertyDeclaration.WithAccessorList(newAccessorList);

        // Add field initializer to property if needed
        if (fieldInitializer != null && !IsDefaultValue(fieldInitializer))
        {
            newProperty = newProperty.WithInitializer(
                SyntaxFactory.EqualsValueClause(fieldInitializer))
                .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken));
        }

        return newProperty;
    }

    private string FindBackingFieldNameInAccessors(PropertyDeclarationSyntax propertyDeclaration)
    {
        // Look through all accessors to find a reference to a backing field
        foreach (AccessorDeclarationSyntax accessor in propertyDeclaration.AccessorList.Accessors)
        {
            IEnumerable<SyntaxNode> nodesToSearch = null;
            
            if (accessor.Body != null)
            {
                nodesToSearch = accessor.Body.DescendantNodes();
            }
            else if (accessor.ExpressionBody != null)
            {
                nodesToSearch = accessor.ExpressionBody.DescendantNodesAndSelf();
            }

            if (nodesToSearch != null)
            {
                foreach (SyntaxNode node in nodesToSearch)
                {
                    if (node is IdentifierNameSyntax identifier)
                    {
                        string name = identifier.Identifier.Text;
                        // Check if this looks like a backing field (starts with _ or is camelCase)
                        if (name.StartsWith("_") || (name.Length > 0 && char.IsLower(name[0])))
                        {
                            return name;
                        }
                    }
                }
            }
        }

        return null;
    }

    private bool IsDefaultValue(ExpressionSyntax expression)
    {
        if (expression is LiteralExpressionSyntax literal)
        {
            if (literal.IsKind(SyntaxKind.NullLiteralExpression))
                return true;
            
            if (literal.IsKind(SyntaxKind.NumericLiteralExpression))
            {
                string value = literal.Token.ValueText;
                return value == "0" || value == "0.0";
            }
            
            if (literal.IsKind(SyntaxKind.FalseLiteralExpression))
                return true;
        }
        else if (expression is DefaultExpressionSyntax)
        {
            return true;
        }

        return false;
    }

    private async Task<SyntaxNode> ReplaceFieldReferencesInDocument(
        SyntaxNode root,
        SemanticModel semanticModel,
        IFieldSymbol fieldSymbol, 
        string propertyName, 
        PropertyDeclarationSyntax originalProperty,
        CancellationToken cancellationToken)
    {
        // Find all identifier tokens that reference the backing field
        List<SyntaxToken> identifiersToReplace = root.DescendantTokens()
            .Where(token => 
                token.IsKind(SyntaxKind.IdentifierToken) && 
                token.Text == fieldSymbol.Name)
            .Where(token =>
            {
                // Get the symbol for this identifier
                IdentifierNameSyntax identifierNode = token.Parent as IdentifierNameSyntax;
                if (identifierNode == null)
                    return false;

                ISymbol symbol = semanticModel.GetSymbolInfo(identifierNode).Symbol;
                if (!symbol?.Equals(fieldSymbol, SymbolEqualityComparer.Default) == true)
                    return false;

                // Don't replace if it's inside the property accessors (those get 'field' keyword)
                PropertyDeclarationSyntax containingProperty = identifierNode.Ancestors().OfType<PropertyDeclarationSyntax>().FirstOrDefault();
                if (containingProperty != null && containingProperty == originalProperty)
                    return false;
                
                return true;
            })
            .ToList();

        // Replace all the field references with the property name
        if (identifiersToReplace.Count > 0)
        {
            root = root.ReplaceTokens(identifiersToReplace, (originalToken, _) =>
            {
                return SyntaxFactory.Identifier(
                    originalToken.LeadingTrivia,
                    propertyName,
                    originalToken.TrailingTrivia);
            });
        }

        return root;
    }
}
