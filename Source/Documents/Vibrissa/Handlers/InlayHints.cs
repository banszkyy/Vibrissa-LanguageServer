using System.Diagnostics;
using System.Text;
using Vibrissa.Compiler;
using Vibrissa.Parsing.AST;
using Vibrissa.Tokens;

namespace Vibrissa.LanguageServer.DocumentManagers;

sealed partial class DocumentVibrissa
{
    public override async Task<IEnumerable<InlayHint>?> InlayHints(InlayHintParams request, CancellationToken cancellationToken)
    {
        await AwaitForCompilation(Version, RecompileLevel.Light, cancellationToken).ConfigureAwait(false);

        MutableRange<SinglePosition> range = request.Range.ToCool();
        List<InlayHint> result = new();
        bool templateHints = true;
        bool parameterNameHints = false;
        bool arrayLengthHints = true;

        static IEnumerable<TypeInstance> EnumerateNestedTypeInstances(TypeInstance v)
        {
            yield return v;
            switch (v)
            {
                case TypeInstanceFunction w:
                    foreach (TypeInstance x in EnumerateNestedTypeInstances(w.FunctionReturnType)) yield return x;
                    foreach (TypeInstance x in w.FunctionParameterTypes.SelectMany(v => EnumerateNestedTypeInstances(v))) yield return x;
                    break;
                case TypeInstancePointer w:
                    foreach (TypeInstance x in EnumerateNestedTypeInstances(w.To)) yield return x;
                    break;
                case TypeInstanceReference w:
                    foreach (TypeInstance x in EnumerateNestedTypeInstances(w.To)) yield return x;
                    break;
                case TypeInstanceSimple w:
                    if (w.TemplateArguments is not null) foreach (TypeInstance x in w.TemplateArguments.Arguments.SelectMany(v => v is TemplateArgumentExpressionType w ? EnumerateNestedTypeInstances(w.Value) : [])) yield return x;
                    break;
                case TypeInstanceStackArray w:
                    foreach (TypeInstance x in EnumerateNestedTypeInstances(w.StackArrayOf)) yield return x;
                    break;
                case MissingTypeInstance: break;
                default: throw new UnreachableException();
            }
        }

        if (arrayLengthHints)
        {
            foreach (TypeInstanceStackArray arrayType in StatementWalker.EnumerateNodes(LastAST, StatementWalkerFilter.At(range)).OfType<TypeInstanceStackArray>())
            {
                if (arrayType.StackArraySize is null
                    && arrayType.CompiledType is not null
                    && arrayType.CompiledType.TryGetLength(out int l))
                {
                    result.Add(new InlayHint()
                    {
                        Kind = InlayHintKind.Parameter,
                        Label = new StringOrInlayHintLabelParts(l.ToString()),
                        Position = arrayType.SquareBrackets.Start.Position.Range.End.ToOmniSharp(),
                        TextEdits = new Container<TextEdit>(new TextEdit()
                        {
                            NewText = l.ToString(),
                            Range = new Range<SinglePosition>(arrayType.SquareBrackets.Start.Position.Range.End, arrayType.SquareBrackets.Start.Position.Range.End).ToOmniSharp(),
                        })
                    });
                }
            }
        }

        foreach (INode item in StatementWalker.EnumerateNodes(LastAST, StatementWalkerFilter.At(range)))
        {
            switch (item)
            {
                case AnyCallExpression v:
                    {
                        if (v.Reference is null) continue;
                        if (templateHints && v.Expression is not TemplateIdentifierInstanceExpression && v.Reference.TemplateArguments is not null && v.Reference.Function.Definition.Template is not null)
                        {
                            StringBuilder? newText = new();
                            List<InlayHintLabelPart> parts = [];
                            newText.Append('<');
                            for (int j = 0; j < v.Reference.Function.Definition.Template.Parameters.Length; j++)
                            {
                                TemplateParameterDefinition i = v.Reference.Function.Definition.Template.Parameters[j];
                                if (parts.Count > 0) parts.Add(new InlayHintLabelPart() { Value = ", " });
                                CompiledTemplateArgument? w = v.Reference.TemplateArguments.TryGetValue(i.Identifier.Content, out CompiledTemplateArgument? w2) ? w2 : null;
                                if (w is null) newText = null;
                                else
                                {
                                    if (j > 0) newText?.Append(", ");
                                    newText?.Append(w.ToString());
                                }
                                parts.Add(new()
                                {
                                    Value = w is null ? "?" : w.ToString(),
                                    Location = w switch
                                    {
                                        CompiledTemplateArgumentType x => x.Value.FinalValue switch
                                        {
                                            AliasType y => y.Definition.Location.ToOmniSharp(),
                                            StructType y => y.Struct.Location.ToOmniSharp(),
                                            EnumType y => y.Definition.Location.ToOmniSharp(),
                                            _ => null,
                                        },
                                        _ => null,
                                    },
                                });
                            }
                            newText?.Append('>');
                            parts.Insert(0, new() { Value = "<" });
                            parts.Add(new() { Value = ">" });
                            result.Add(new()
                            {
                                Kind = InlayHintKind.Type,
                                Label = new StringOrInlayHintLabelParts(parts),
                                Position = v.Expression.Position.Range.End.ToOmniSharp(),
                                TextEdits = new Container<TextEdit>(new TextEdit()
                                {
                                    NewText = newText?.ToString()!,
                                    Range = newText is null ? null! : new Range<SinglePosition>(v.Expression.Position.Range.End, v.Expression.Position.Range.End).ToOmniSharp(),
                                })
                            });
                        }

                        if (parameterNameHints)
                        {
                            int j = v.Expression is FieldExpression ? 1 : 0;
                            for (int i = 0; i < v.Arguments.Arguments.Length; i++)
                            {
                                ArgumentExpression a = v.Arguments.Arguments[i];
                                ParameterDefinition b = v.Reference.Function.Definition.Parameters[i + j];
                                result.Add(new()
                                {
                                    Kind = InlayHintKind.Parameter,
                                    Label = new StringOrInlayHintLabelParts([new() { Value = b.Identifier.Content, Location = new Vibrissa.Location(b.Identifier.Position, b.File).ToOmniSharp() },
                                    new() { Value = ":" },
                                ]),
                                    Position = a.Position.Range.Start.ToOmniSharp(),
                                    PaddingRight = true,
                                });
                            }
                        }
                        break;
                    }
                case IndexCallExpression v:
                    {
                        if (v.Reference is null) continue;

                        if (parameterNameHints)
                        {
                            ArgumentExpression a = v.Index;
                            ParameterDefinition b = v.Reference.Definition.Parameters[1];
                            result.Add(new()
                            {
                                Kind = InlayHintKind.Parameter,
                                Label = new StringOrInlayHintLabelParts([
                                    new() { Value = b.Identifier.Content, Location = new Vibrissa.Location(b.Identifier.Position, b.File).ToOmniSharp() },
                                new() { Value = ":" },
                            ]),
                                Position = a.Position.Range.Start.ToOmniSharp(),
                                PaddingRight = true,
                            });
                        }
                        break;
                    }
                case ConstructorCallExpression v:
                    {
                        if (v.Reference is null) continue;

                        if (parameterNameHints)
                        {
                            for (int i = 0; i < v.Arguments.Arguments.Length; i++)
                            {
                                ArgumentExpression a = v.Arguments.Arguments[i];
                                ParameterDefinition b = v.Reference.Definition.Parameters[i];
                                result.Add(new()
                                {
                                    Kind = InlayHintKind.Parameter,
                                    Label = new StringOrInlayHintLabelParts([
                                        new() { Value = b.Identifier.Content, Location = new Vibrissa.Location(b.Identifier.Position, b.File).ToOmniSharp() },
                                    new() { Value = ":" },
                                ]),
                                    Position = a.Position.Range.Start.ToOmniSharp(),
                                    PaddingRight = true,
                                });
                            }
                        }
                        break;
                    }
            }
        }

        return result;
    }
}
