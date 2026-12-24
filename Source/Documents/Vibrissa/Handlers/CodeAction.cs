using System.Collections.Immutable;
using System.Text;
using Vibrissa.Compiler;
using Vibrissa.Parsing.AST;
using Vibrissa.Tokens;

namespace Vibrissa.LanguageServer.DocumentManagers;

sealed partial class DocumentVibrissa
{
    public override async Task<IEnumerable<CommandOrCodeAction>?> CodeAction(CodeActionParams request, CancellationToken cancellationToken)
    {
        await AwaitForCompilation(Version, RecompileLevel.Light, cancellationToken).ConfigureAwait(false);

        List<CommandOrCodeAction> result = new();

        Range<SinglePosition> range = request.Range.ToCool();

        if (LastAST.GetStatementAt(range.Start, out var statement))
        {
            if (statement is VariableDefinition variableDefinition)
            {
                if (variableDefinition.Type.Position.Range.Contains(range.Start))
                {
                    if (variableDefinition.InitialValue?.CompiledType is not null)
                    {
                        if (variableDefinition.Type is TypeInstanceSimple simpleType && simpleType.Identifier.Content == StatementKeywords.Var)
                        {
                            result.Add(new CodeAction()
                            {
                                Kind = CodeActionKind.RefactorRewrite,
                                Title = "Use explicit type",
                                Edit = new WorkspaceEdit()
                                {
                                    Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>()
                                    {
                                        {
                                            Uri,
                                            new TextEdit[]
                                            {
                                                new()
                                                {
                                                    Range = variableDefinition.Type.Position.Range.ToOmniSharp(),
                                                    NewText = variableDefinition.InitialValue.CompiledType.ToString(),
                                                }
                                            }
                                        }
                                    }
                                }
                            });
                        }
                        else if (variableDefinition.InitialValue?.CompiledType.ToString() == variableDefinition.Type.ToString())
                        {
                            result.Add(new CodeAction()
                            {
                                Kind = CodeActionKind.RefactorRewrite,
                                Title = "Use implicit type",
                                Edit = new WorkspaceEdit()
                                {
                                    Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>()
                                    {
                                        {
                                            Uri,
                                            new TextEdit[]
                                            {
                                                new()
                                                {
                                                    Range = variableDefinition.Type.Position.Range.ToOmniSharp(),
                                                    NewText = StatementKeywords.Var,
                                                }
                                            }
                                        }
                                    }
                                }
                            });
                        }
                    }
                }
            }
        }

        HashSet<CompiledStatement> visitedStatements = new();
        foreach (CompiledStatement v in StatementWalker.EnumerateNodes(LastCompilerResult, StatementWalkerFilter.All))
        {
            if (v.Location.File != Uri) continue;

            if (v is CompiledFunctionCall compiledFunctionCall && v.Location.Position.Range.Contains(range.Start))
            {
                CompiledFunction? f = LastCompilerResult.Functions.FirstOrDefault(v => Vibrissa.Utils.ReferenceEquals(v.Function, compiledFunctionCall.Function.Template) && StatementCompiler.TemplateArgumentsEquals(v.TemplateArguments, compiledFunctionCall.Function.TemplateArguments));

                if (f is null) break;

                Logger.Trace($"compiledFunctionCall: {compiledFunctionCall}");
                Logger.Trace($"f: {f}");

                if (f.Function.Parameters.Length != compiledFunctionCall.Arguments.Length) continue;
                if (!visitedStatements.Add(v)) continue;

                StatementCompiler.InlineContext inlineContext = new()
                {
                    Arguments = f.Function.Parameters
                        .Select((value, i) => (value.Identifier, compiledFunctionCall.Arguments[i]))
                        .ToImmutableDictionary(v => v.Identifier, v => v.Item2),
                };

                if (StatementCompiler.InlineFunction(f.Body, inlineContext, out CompiledStatement? inlined1, out DiagnosticAt? inlineError))
                {
                    Stringifier.Builder builder = new()
                    {
                        IndentLevel = compiledFunctionCall.Location.Position.Range.Start.Character / 4,
                    };
                    Stringifier.Stringify(inlined1, builder);
                    result.Add(new CodeAction()
                    {
                        Kind = CodeActionKind.RefactorInline,
                        Title = $"Inline {f.Function.ToReadable()}",
                        Edit = new WorkspaceEdit()
                        {
                            Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>()
                            {
                                {
                                    Uri,
                                    new TextEdit[]
                                    {
                                        new()
                                        {
                                            Range = compiledFunctionCall.Location.Position.Range.ToOmniSharp(),
                                            NewText = builder.ToString(),
                                        }
                                    }
                                }
                            }
                        }
                    });
                }
                else
                {
                    Logger.Trace($"Failed to inline {f.ToReadable()}: {inlineError}");
                }
            }
        }

        {
            for (int i = 0; i < LastAST.TopLevelStatements.Length; i++)
            {
                if (LastAST.TopLevelStatements[i].Location.File == Uri
                    && LastAST.TopLevelStatements[i] is VariableDefinition variableDefinition
                    && variableDefinition.InitialValue is NewInstanceExpression newInstance
                    && newInstance.Initialization is null)
                {
                    List<SimpleAssignmentStatement> setters = new();
                    for (int j = i + 1; j < LastAST.TopLevelStatements.Length; j++)
                    {
                        if (LastAST.TopLevelStatements[j].Location.File == Uri
                            && LastAST.TopLevelStatements[j] is SimpleAssignmentStatement setter
                            && setter.Target is FieldExpression fieldAccess
                            && fieldAccess.Object is IdentifierExpression variableAccess
                            && variableAccess.Identifier.Content == variableDefinition.Identifier.Content)
                        {
                            setters.Add(setter);
                        }
                        else
                        {
                            break;
                        }
                    }

                    Position position = variableDefinition.Location.Position.Union(setters.Select(v => v.Position.Union(v.Semicolon?.Position ?? v.Position)));

                    if (setters.Count > 0 && RangeUtils.Overlaps(position.Range, range))
                    {
                        var ir = new List<FormatIRNode>();
                        BuildFormatIR(new List<INode>()
                        {
                            new VariableDefinition(
                                variableDefinition.Attributes,
                                variableDefinition.Modifiers,
                                variableDefinition.Type,
                                variableDefinition.Identifier,
                                new NewInstanceExpression(
                                    newInstance.Keyword,
                                    newInstance.Type,
                                    new InitializationExpression(
                                        setters.Select(v => new InitializationExpressionItem(
                                            new PhantomToken("=", TokenType.Operator),
                                            (v.Target as FieldExpression)!.Identifier,
                                            v.Value,
                                            new PhantomToken(","),
                                            v.File
                                        )).ToImmutableArray(),
                                        TokenPair.CreateAnonymous("{", "}"),
                                        newInstance.File
                                    ),
                                    newInstance.File
                                ),
                                variableDefinition.File),
                        }, ir, position.Range.Start.Character / 4, null);
                        StringBuilder stringBuilder = new();
                        StringifyFormatIR(ir, stringBuilder, new()
                        {
                            Indentation = "    ",
                        });

                        result.Add(new CodeAction()
                        {
                            Kind = CodeActionKind.RefactorRewrite,
                            Title = $"Use object initializer",
                            Edit = new WorkspaceEdit()
                            {
                                Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>()
                                {
                                    {
                                        Uri,
                                        new TextEdit[]
                                        {
                                            new()
                                            {
                                                Range = position.Range.ToOmniSharp(),
                                                NewText = stringBuilder.ToString(),
                                            }
                                        }
                                    }
                                }
                            }
                        });
                    }
                }
            }
        }

        return result;
    }
}
