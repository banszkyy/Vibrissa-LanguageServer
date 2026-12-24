using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;
using Vibrissa;
using Vibrissa.Compiler;
using Vibrissa.Parsing;
using Vibrissa.Parsing.AST;

namespace Vibrissa.LanguageServer.DocumentManagers;

sealed partial class DocumentVibrissa
{
    public override async Task<SignatureHelp?> SignatureHelp(SignatureHelpParams e, CancellationToken cancellationToken)
    {
        await AwaitForCompilation(Version, RecompileLevel.Light, cancellationToken).ConfigureAwait(false);

        SinglePosition p = e.Position.ToCool();

        Expression? call = null;

        foreach (INode item in StatementWalker.EnumerateNodes(LastSuccessfulAST, StatementWalkerFilter.At(p)))
        {
            if (item is AnyCallExpression anyCall0)
            {
                if (!new Position(anyCall0.Arguments.Brackets).Range.Contains(p)) continue;
                call = anyCall0;
                Logger.Info($"Call found");
            }
            else if (item is ConstructorCallExpression constructorCall0)
            {
                if (!new Position(constructorCall0.Arguments.Brackets).Range.Contains(p)) continue;
                call = constructorCall0;
                Logger.Info($"Constructor call found");
            }
            else if (item is VariableDefinition variableDeclaration)
            {
                if (variableDeclaration.Type is TypeInstanceFunction functionType
                    && functionType.FunctionReturnType is TypeInstanceSimple typeInstanceSimple
                    && typeInstanceSimple.TemplateArguments is null)
                {
                    if (!new Position(functionType.Brackets).Range.Contains(p)) continue;
                    call = new AnyCallExpression(
                        new IdentifierExpression(typeInstanceSimple.Identifier, typeInstanceSimple.File),
                        ArgumentListExpression.CreateAnonymous(functionType.Brackets, functionType.File),
                        functionType.File
                    );
                    Logger.Warn($"Converting {functionType} to {call}");
                }
            }
        }

        if (call is null)
        {
            Logger.Warn($"No call");
            return null;
        }

        switch (call)
        {
            case AnyCallExpression anyCall:
                {
                    if (!anyCall.ToFunctionCall(out FunctionCallExpression? functionCall))
                    {
                        Logger.Warn($"Invalid anyCall {anyCall}");
                        return null;
                    }

                    int activeArgument = 0;
                    for (int i = 0; i < anyCall.Arguments.Commas.Length; i++)
                    {
                        if (p >= anyCall.Arguments.Commas[i].Position.Range.End)
                            activeArgument = i + 1;
                    }

                    ImmutableArray<GeneralType?> methodArgumentTypes = functionCall.MethodArguments.Select(v => v.CompiledType).ToImmutableArray();

                    IEnumerable<CompiledFunctionDefinition> candidatesBuilder = LastSuccessfulCompilerResult.FunctionDefinitions
                        .Where(v =>
                        {
                            if (v.Identifier != functionCall.Identifier.Content) return false;
                            if (!v.Definition.CanUse(Uri)) return false;
                            //if (methodArgumentTypes.Length > v.Parameters.Length) return false;
                            return true;
                        });

                    if (functionCall.Object is not null)
                    {
                        Logger.Info($"Filtering extension functions ...");

                        candidatesBuilder = candidatesBuilder.Where(v => v.Definition.IsExtension);

                        if (functionCall.Object.Value.CompiledType is not null)
                        {
                            GeneralType passed = functionCall.Object.Value.CompiledType;
                            Logger.Info($"Filtering functions with `this` parameter and type `{passed}`");
                            candidatesBuilder = candidatesBuilder
                                .Where(v =>
                                    StatementCompiler.IsAssignable(passed, v.Parameters[0].Type, out _, out _)
                                    || StatementCompiler.IsAssignable(new PointerType(passed), v.Parameters[0].Type, out _, out _)
                                    || StatementCompiler.IsAssignable(new ReferenceType(passed), v.Parameters[0].Type, out _, out _));
                        }
                        else
                        {
                            Logger.Warn($"Method anyCall object type is null ({functionCall.Object.Value})");
                        }
                    }

                    ImmutableArray<CompiledFunctionDefinition> candidates = candidatesBuilder.ToImmutableArray();

                    int? activeSignature = null;
                    if (anyCall.Reference is not null)
                    {
                        for (int i = 0; i < candidates.Length; i++)
                        {
                            if (candidates[i] == anyCall.Reference.Function)
                            {
                                activeSignature = i;
                                break;
                            }
                        }
                    }

                    foreach (var candidate in candidates)
                    {
                        Logger.Info(candidate.ToString());
                    }

                    return new SignatureHelp()
                    {
                        ActiveSignature = activeSignature,
                        ActiveParameter = activeArgument,
                        Signatures = new Container<SignatureInformation>(
                            candidates.Select(v =>
                            {
                                StringBuilder label = new();
                                List<(int, int)> parameters = new();
                                label.Append(v.Type.ToString());
                                label.Append(' ');

                                if (v.Definition.IsExtension)
                                {
                                    label.Append(v.Parameters[0].Type.ToString());
                                    label.Append('.');
                                }

                                label.Append(v.Identifier);

                                if (v.Definition.Template is not null)
                                {
                                    label.Append('<');
                                    label.AppendJoin(", ", v.Definition.Template.Parameters.Select(v => v.Identifier.Content));
                                    label.Append('>');
                                }

                                label.Append('(');
                                bool addComma = false;
                                for (int i = 0; i < v.Parameters.Length; i++)
                                {
                                    if (v.Parameters[i].Definition.IsThis) continue;
                                    if (addComma) label.Append(", ");
                                    addComma = true;

                                    CompiledParameter p = v.Parameters[i];
                                    label.Append(p.Type);
                                    label.Append(' ');
                                    parameters.Add((label.Length, label.Length + p.Identifier.Length));
                                    label.Append(p.Identifier);
                                }
                                label.Append(')');
                                return new SignatureInformation()
                                {
                                    Label = label.ToString(),
                                    ActiveParameter = activeArgument < v.Parameters.Length ? activeArgument : null,
                                    Parameters = new Container<ParameterInformation>(parameters.Select(p => new ParameterInformation() { Label = new ParameterInformationLabel(p), })),
                                    Documentation =
                                        GetCommentDocumentation(v.Definition, out string? docs)
                                        ? new StringOrMarkupContent(new MarkupContent()
                                        {
                                            Kind = MarkupKind.Markdown,
                                            Value = docs,
                                        })
                                        : null,
                                };
                            })
                        ),
                    };
                }

            case ConstructorCallExpression constructorCall when constructorCall.Type is TypeInstanceSimple simpleObjectType:
                {
                    int activeArgument = 0;
                    for (int i = 0; i < constructorCall.Arguments.Commas.Length; i++)
                    {
                        if (p >= constructorCall.Arguments.Commas[i].Position.Range.End)
                            activeArgument = i + 1;
                    }

                    ImmutableArray<GeneralType?> methodArgumentTypes = constructorCall.Arguments.Arguments.Select(v => v.CompiledType).ToImmutableArray();

                    IEnumerable<CompiledGeneralFunctionDefinition> candidatesBuilder = LastSuccessfulCompilerResult.GeneralFunctionDefinitions
                        .Where(v =>
                        {
                            if (v.Identifier != BuiltinFunctionIdentifiers.Initializer) return false;
                            if (v.Context.Identifier != simpleObjectType.Identifier.Content) return false;
                            if (!v.Definition.CanUse(Uri)) return false;
                            return true;
                        });

                    ImmutableArray<CompiledGeneralFunctionDefinition> candidates = candidatesBuilder.ToImmutableArray();

                    int? activeSignature = null;
                    if (constructorCall.Reference is not null)
                    {
                        for (int i = 0; i < candidates.Length; i++)
                        {
                            if (candidates[i] == constructorCall.Reference)
                            {
                                activeSignature = i;
                                break;
                            }
                        }
                    }

                    foreach (var candidate in candidates)
                    {
                        Logger.Info(candidate.ToString());
                    }

                    return new SignatureHelp()
                    {
                        ActiveSignature = activeSignature,
                        ActiveParameter = activeArgument,
                        Signatures = new Container<SignatureInformation>(
                            candidates.Select(v =>
                            {
                                StringBuilder label = new();
                                List<(int, int)> parameters = new();
                                label.Append("new ");
                                label.Append(v.Context.Definition.Identifier.Content);

                                if (v.Context.Definition.Template is not null)
                                {
                                    label.Append('<');
                                    label.AppendJoin(", ", v.Context.Definition.Template.Parameters.Select((v, i) => i < (simpleObjectType.TemplateArguments?.Arguments.Length ?? 0) ? simpleObjectType.TemplateArguments!.Arguments[i].ToString() : "?"));
                                    label.Append('>');
                                }

                                label.Append('(');
                                bool addComma = false;
                                for (int i = 0; i < v.Parameters.Length; i++)
                                {
                                    if (v.Parameters[i].Definition.IsThis) continue;
                                    if (addComma) label.Append(", ");
                                    addComma = true;

                                    CompiledParameter p = v.Parameters[i];
                                    label.Append(p.Type);
                                    label.Append(' ');
                                    parameters.Add((label.Length, label.Length + p.Identifier.Length));
                                    label.Append(p.Identifier);
                                }
                                label.Append(')');
                                return new SignatureInformation()
                                {
                                    Label = label.ToString(),
                                    ActiveParameter = activeArgument < v.Parameters.Length ? activeArgument : null,
                                    Parameters = new Container<ParameterInformation>(parameters.Select(p => new ParameterInformation() { Label = new ParameterInformationLabel(p), })),
                                    Documentation =
                                        GetCommentDocumentation(v.Definition, out string? docs)
                                        ? new StringOrMarkupContent(new MarkupContent()
                                        {
                                            Kind = MarkupKind.Markdown,
                                            Value = docs,
                                        })
                                        : null,
                                };
                            })
                        ),
                    };
                }

            default:
                throw new UnreachableException(call.GetType().ToString());
        }
    }
}
