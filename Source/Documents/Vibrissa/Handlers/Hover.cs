using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;
using Vibrissa.Compiler;
using Vibrissa.Parsing;
using Vibrissa.Parsing.AST;
using Vibrissa.Tokens;

namespace Vibrissa.LanguageServer.DocumentManagers;

sealed partial class DocumentVibrissa
{
    class DefinitionHover
    {
        public string Definition { get; }
        public string? Extra { get; }

        public DefinitionHover(string definition, string? extra = null)
        {
            Definition = definition;
            Extra = extra;
        }
    }

    static string GetFunctionHoverImpl<TFunction>(TFunction function, ImmutableDictionary<string, CompiledTemplateArgument>? templateArguments)
       where TFunction : ICompiledFunctionDefinition, ICompiledDefinition<FunctionThingDefinition>
    {
        StringBuilder builder = new();

        IEnumerable<Token> modifiers = StatementExtensions.GetVisibleModifiers(function.Definition.Modifiers);
        if (modifiers.Any())
        {
            builder.AppendJoin(' ', modifiers);
            builder.Append(' ');
        }

        builder.Append(GeneralType.TryInsertTemplateParameters(function.Type, templateArguments) ?? function.Type);
        builder.Append(' ');
        builder.Append(function.Definition.Identifier.ToString());
        if (function.Definition.Template is not null)
        {
            builder.Append('<');
            builder.AppendJoin(", ", templateArguments is not null ? function.Definition.Template.Parameters.Select(v => templateArguments[v.Identifier.Content].ToString()) : function.Definition.Template.Parameters.Select(v => v.Identifier.Content));
            builder.Append('>');
        }
        builder.Append('(');
        for (int i = 0; i < function.Definition.Parameters.Length; i++)
        {
            if (i > 0) builder.Append(", ");
            builder.AppendJoin(' ', function.Definition.Parameters[i].Modifiers);
            if (function.Definition.Parameters[i].Modifiers.Length > 0)
            { builder.Append(' '); }

            builder.Append(GeneralType.TryInsertTemplateParameters(function.Parameters[i].Type, templateArguments).ToString());

            builder.Append(' ');
            builder.Append(function.Parameters[i].Identifier);
            builder.Append(function.Parameters[i].Definition.SpreadOperator?.ToString());
        }
        builder.Append(')');
        return builder.ToString();
    }
    DefinitionHover GetFunctionHover<TFunction>(TFunction function, ImmutableDictionary<string, CompiledTemplateArgument>? templateArguments)
       where TFunction : ICompiledFunctionDefinition, ICompiledDefinition<FunctionThingDefinition>
    {
        string def = GetFunctionHoverImpl(function, templateArguments);

        if (templateArguments is null)
        {
            StringBuilder defBuilder = new();
            foreach (CompiledFunction f in LastCompilerResult.Functions)
            {
                if (!Vibrissa.Utils.ReferenceEquals(f.Function, function)) continue;
                defBuilder.AppendLine(GetFunctionHoverImpl(f.Function, f.TemplateArguments));
            }
            if (defBuilder.Length > 0)
            {
                def = defBuilder.ToString().Trim();
            }
        }

        StringBuilder extraBuilder = new();
        foreach (CompiledFunction f in LastCompilerResult.Functions)
        {
            if (!Vibrissa.Utils.ReferenceEquals(f.Function, function)) continue;
            if (templateArguments is not null && !StatementCompiler.TemplateArgumentsEquals(f.TemplateArguments, templateArguments)) continue;

            List<string> flagsLineBuilder = new();
            if (f.Function.IsMsilCompatible)
            {
                flagsLineBuilder.Add($"MSIL Compatible");
            }
            if (f.Flags != FunctionFlags.None)
            {
                foreach (FunctionFlags w in Enum.GetValues<FunctionFlags>())
                {
                    if (w == FunctionFlags.None) continue;
                    if (!f.Flags.HasFlag(w)) continue;
                    flagsLineBuilder.Add(w switch
                    {
                        FunctionFlags.None => throw new UnreachableException(),
                        FunctionFlags.CapturesGlobalVariables => "Captures Global Variables",
                        FunctionFlags.AllocatesMemory => "Allocates Memory",
                        FunctionFlags.DeallocatesMemory => "Deallocates Memory",
                        _ => w.ToString(),
                    });
                }
            }
            if (flagsLineBuilder.Count > 0)
            {
                extraBuilder.AppendLine(string.Join(" | ", flagsLineBuilder));
            }
            if (!f.CapturedLocals.IsDefaultOrEmpty)
            {
                extraBuilder.AppendLine(string.Join(", ", f.CapturedLocals.Select(v => $"{(v.ByRef ? "&" : "")}{(v.Variable is null ? v.Parameter!.Identifier : v.Variable.Identifier)}")));
            }
            break;
        }
        string? extra = extraBuilder.Length > 0 ? extraBuilder.ToString().Trim() : null;

        return new DefinitionHover(def, extra);
    }

    DefinitionHover? GetDefinitionHover(object? definition) => definition switch
    {
        null => null,
        INode v => GetDefinitionHover(v),
        CompiledOperatorDefinition v => GetFunctionHover(v, null),
        CompiledFunctionDefinition v => GetFunctionHover(v, null),
        CompiledGeneralFunctionDefinition v => GetFunctionHover(v, null),
        CompiledVariableDefinition v => new DefinitionHover($"({(v.IsGlobal && !v.IsOnlyUsedLocally ? "global" : "local")}) {string.Join(null, StatementExtensions.GetVisibleModifiers(v.Definition.Modifiers).Select(v => $"{v} "))}{v.Type} {v.Identifier}"),
        CompiledVariableConstant v => new DefinitionHover($"{string.Join(null, StatementExtensions.GetVisibleModifiers(v.Definition.Modifiers).Select(v => $"{v} "))}{v.Type} {v.Identifier}{(v.Value.IsNull ? "" : $" = {v.Value.ToStringValue()}")}"),
        CompiledParameter v => GetDefinitionHover(v.Definition),
        CompiledField v => GetDefinitionHover(v.Definition),
        CompiledStruct v => GetDefinitionHover(v.Definition),
        CompiledEnum v => GetDefinitionHover(v.Definition),
        CompiledEnumMember v => new DefinitionHover($"{v.Enum.Identifier} {v.Enum.Identifier}.{v.Identifier} = {v.Value}"),
        CompiledAlias v => GetDefinitionHover(v.Definition),
        StatementCompiler.FunctionQueryResult<CompiledFunctionDefinition> v => GetFunctionHover(v.Function, v.TemplateArguments),
        StatementCompiler.FunctionQueryResult<CompiledOperatorDefinition> v => GetFunctionHover(v.Function, v.TemplateArguments),
        StatementCompiler.FunctionQueryResult<CompiledGeneralFunctionDefinition> v => GetFunctionHover(v.Function, v.TemplateArguments),
        _ => null,
    };

    static DefinitionHover? GetDefinitionHover(INode? definition) => definition switch
    {
        null => null,
        VariableDefinition v => new DefinitionHover($"{string.Join(null, StatementExtensions.GetVisibleModifiers(v.Modifiers).Select(v => $"{v} "))}{v.Type} {v.Identifier}"),
        ParameterDefinition v => new DefinitionHover($"(parameter) {string.Join(null, StatementExtensions.GetVisibleModifiers(v.Modifiers).Select(v => $"{v} "))}{v.Type} {v.Identifier}{v.SpreadOperator}"),
        FieldDefinition v => new DefinitionHover($"(field) {string.Join(null, StatementExtensions.GetVisibleModifiers(v.Modifiers).Select(v => $"{v} "))}{v.Type} {v.Context.Identifier}.{v.Identifier}"),
        StructDefinition v => new DefinitionHover($"{string.Join(null, StatementExtensions.GetVisibleModifiers(v.Modifiers).Select(v => $"{v} "))}{DeclarationKeywords.Struct} {v.Identifier}"),
        EnumDefinition v => new DefinitionHover($"{string.Join(null, StatementExtensions.GetVisibleModifiers(v.Modifiers).Select(v => $"{v} "))}{DeclarationKeywords.Enum} {v.Identifier}{(v.Type is null ? null : $" : {v.Type}")}"),
        AliasDefinition v => new DefinitionHover($"{string.Join(null, StatementExtensions.GetVisibleModifiers(v.Modifiers).Select(v => $"{v} "))}{DeclarationKeywords.Alias} {v.Identifier} = {v.Value}"),
        TemplateParameterDefinition v => new DefinitionHover($"(template parameter) {v.Identifier.Content}"),
        _ => null,
    };

    public override async Task<Hover?> Hover(HoverParams e, CancellationToken cancellationToken)
    {
        SinglePosition position = e.Position.ToCool();

        Range<SinglePosition>? range = default;
        DefinitionHover? definitionHover = null;
        string? docsHover = null;

        {
            foreach (ICompiledNode node in StatementWalker.EnumerateNodes(LastCompilerResult, StatementWalkerFilter.In(Uri)))
            {
                Position checkPosition = StatementExtensions.GetInteractivePosition(node);
                if (!checkPosition.Range.Contains(position)) continue;

                switch (node)
                {
                    case CompiledFunctionDefinition functionDefinition:
                        definitionHover = GetDefinitionHover(functionDefinition);
                        docsHover = GetCommentDocumentation(functionDefinition.Definition);
                        goto scanFinish;
                    case CompiledGeneralFunctionDefinition generalFunctionDefinition:
                        definitionHover = GetDefinitionHover(generalFunctionDefinition);
                        docsHover = GetCommentDocumentation(generalFunctionDefinition.Definition);
                        goto scanFinish;
                    case CompiledOperatorDefinition operatorDefinition:
                        definitionHover = GetDefinitionHover(operatorDefinition);
                        docsHover = GetCommentDocumentation(operatorDefinition.Definition);
                        goto scanFinish;
                    case CompiledParameter parameterDefinition:
                        definitionHover = GetDefinitionHover(parameterDefinition);
                        docsHover = GetCommentDocumentation(parameterDefinition.Definition);
                        goto scanFinish;
                    case CompiledStruct structDefinition:
                        definitionHover = GetDefinitionHover(structDefinition);
                        docsHover = GetCommentDocumentation(structDefinition.Definition);
                        goto scanFinish;
                    case CompiledField fieldDefinition:
                        definitionHover = GetDefinitionHover(fieldDefinition);
                        docsHover = GetCommentDocumentation(fieldDefinition.Definition);
                        goto scanFinish;
                    case CompiledEnum enumDefinition:
                        definitionHover = GetDefinitionHover(enumDefinition);
                        docsHover = GetCommentDocumentation(enumDefinition.Definition);
                        goto scanFinish;
                    case CompiledEnumMember enumMemberDefinition:
                        definitionHover = GetDefinitionHover(enumMemberDefinition);
                        docsHover = GetCommentDocumentation(enumMemberDefinition.Definition);
                        goto scanFinish;
                    case ParameterDefinition parameterDefinition:
                        definitionHover = GetDefinitionHover(parameterDefinition);
                        docsHover = GetCommentDocumentation(parameterDefinition);
                        goto scanFinish;
                    case CompiledVariableDefinition variableDefinition:
                        definitionHover = GetDefinitionHover(variableDefinition);
                        docsHover = GetCommentDocumentation(variableDefinition);
                        goto scanFinish;
                    case CompiledVariableConstant variableDefinition:
                        definitionHover = GetDefinitionHover(variableDefinition);
                        docsHover = GetCommentDocumentation(variableDefinition);
                        goto scanFinish;
                    case CompiledStackString stackString:
                        definitionHover = new DefinitionHover($"{(stackString.IsNullTerminated ? "(null terminated) " : null)}({stackString.Type})\"{stackString.Value.Escape()}\"");
                        goto scanFinish;
                    case CompiledString stringInstance:
                        definitionHover = new DefinitionHover($"({stringInstance.Type})\"{stringInstance.Value.Escape()}\"");
                        goto scanFinish;
                    default:
                        Logger.Debug($"Unknown node {node.GetType()}");
                        break;
                }
            }

            foreach (INode node in StatementWalker.EnumerateNodes(LastAST, StatementWalkerFilter.At(position)))
            {
                Position checkPosition = StatementExtensions.GetInteractivePosition(node);
                if (!checkPosition.Range.Contains(position)) continue;

                switch (node)
                {
                    case AttributeDecorator attributeDecorator:
                        range = checkPosition.Range;
                        definitionHover = null;
                        docsHover = attributeDecorator.Identifier.Content switch
                        {
                            AttributeConstants.MSILIncompatibleIdentifier => "Marks the function not compatible with MSIL, therefore it won't be optimized using the IL generator",
                            AttributeConstants.BuiltinIdentifier => "Marks the function as built-in, so it will be used by the compiler to generate code for syntax sugars",
                            AttributeConstants.ExposeIdentifier => "Marks the function as exposable, so it can be called from outside the interpreter",
                            AttributeConstants.ExternalIdentifier => "Marks the function as external, as it's implementation is defined outside the interpreter",
                            AttributeConstants.InternalType => "Marks the type as the default one for the specified kind of values",
                            AttributeConstants.InternalIdentifier => "Marks this constant for use by the compiler for some internal stuff",
                            _ => null,
                        };
                        goto scanFinish;
                    case ParameterDefinition parameterDefinition:
                        range = checkPosition.Range;
                        definitionHover = GetDefinitionHover(parameterDefinition);
                        docsHover = GetCommentDocumentation(parameterDefinition);
                        goto scanFinish;
                    case StructDefinition structDefinition:
                        range = checkPosition.Range;
                        definitionHover = GetDefinitionHover(structDefinition);
                        docsHover = GetCommentDocumentation(structDefinition);
                        goto scanFinish;
                    case FieldDefinition fieldDefinition:
                        range = checkPosition.Range;
                        definitionHover = GetDefinitionHover(fieldDefinition);
                        docsHover = GetCommentDocumentation(fieldDefinition);
                        goto scanFinish;
                    case EnumDefinition enumDefinition:
                        range = checkPosition.Range;
                        definitionHover = GetDefinitionHover(enumDefinition);
                        docsHover = GetCommentDocumentation(enumDefinition);
                        goto scanFinish;
                    case EnumMemberDefinition enumMemberDefinition:
                        range = checkPosition.Range;
                        definitionHover = GetDefinitionHover(enumMemberDefinition);
                        docsHover = GetCommentDocumentation(enumMemberDefinition);
                        goto scanFinish;
                    case UsingDirective usingDirective:
                        range = checkPosition.Range;
                        if (usingDirective.CompiledUri != null)
                        {
                            definitionHover = new DefinitionHover($"{usingDirective.Keyword} \"{usingDirective.CompiledUri}\"");
                        }
                        goto scanFinish;
                    case TypeInstanceSimple typeInstanceSimple:
                        range = checkPosition.Range;

                        IDefinition? typeDefinition = null;

                        if (typeInstanceSimple.CompiledType is not null)
                        {
                            typeDefinition = typeInstanceSimple.CompiledType switch
                            {
                                AliasType v => v.Definition.Definition,
                                EnumType v => v.Definition.Definition,
                                UnresolvedTemplateType v => v.Definition,
                                StructType v => v.Struct.Definition,
                                _ => null,
                            };
                        }

                        if (typeInstanceSimple.CompiledTypeExpression is not null)
                        {
                            typeDefinition = typeInstanceSimple.CompiledTypeExpression switch
                            {
                                CompiledAliasTypeExpression v => v.Definition.Definition,
                                CompiledEnumTypeExpression v => v.Definition.Definition,
                                CompiledUnresolvedTemplateTypeExpression v => v.Definition,
                                CompiledStructTypeExpression v => v.Struct.Definition,
                                _ => null,
                            };
                        }

                        if (typeDefinition is not null)
                        {
                            definitionHover = GetDefinitionHover(typeDefinition);
                            docsHover = GetCommentDocumentation(typeDefinition);
                        }
                        goto scanFinish;
                    case ISmallNode smallNode:
                        range = checkPosition.Range;

                        switch (smallNode)
                        {
                            case IntLiteralExpression intLiteralExpression:
                                {
                                    StringBuilder numbers = new();
                                    string base2 = Convert.ToString(intLiteralExpression.Value, 2);
                                    string base10 = Convert.ToString(intLiteralExpression.Value, 10);
                                    string base16 = Convert.ToString(intLiteralExpression.Value, 16);
                                    string? _char = intLiteralExpression.Value is >= char.MinValue and <= char.MaxValue ? ((char)intLiteralExpression.Value).Escape() : null;

                                    if (base2.Length > 4)
                                    {
                                        if (base2.Length % 8 > 0)
                                        {
                                            base2 = new string('0', 8 - (base2.Length % 8)) + base2;
                                        }

                                        base2 = "_" + string.Join('_', base2.Chunk(8).Select(v => new string(v)));
                                    }

                                    string? type =
                                        intLiteralExpression.CompiledType is not null
                                        ? $"({intLiteralExpression.CompiledType})"
                                        : null;

                                    numbers.Append($"{type}0b{base2}\n");
                                    numbers.Append($"{type}{base10}\n");
                                    numbers.Append($"{type}0x{base16}\n");
                                    if (_char is not null) numbers.Append($"{type}'{_char}'");
                                    definitionHover = new DefinitionHover(numbers.ToString());
                                    goto scanFinish;
                                }
                            case FloatLiteralExpression floatLiteralExpression:
                                {
                                    string? type =
                                        floatLiteralExpression.CompiledType is not null
                                        ? $"({floatLiteralExpression.CompiledType})"
                                        : null;

                                    definitionHover = new DefinitionHover($"{type}{Convert.ToString(floatLiteralExpression.Value)}");
                                    goto scanFinish;
                                }
                            case CharLiteralExpression charLiteralExpression:
                                {
                                    StringBuilder numbers = new();
                                    string base2 = Convert.ToString(charLiteralExpression.Value, 2);
                                    string base10 = Convert.ToString(charLiteralExpression.Value, 10);
                                    string base16 = Convert.ToString(charLiteralExpression.Value, 16);
                                    string _char = charLiteralExpression.Value.Escape();

                                    if (base2.Length > 4)
                                    {
                                        if (base2.Length % 8 > 0)
                                        {
                                            base2 = new string('0', 8 - (base2.Length % 8)) + base2;
                                        }

                                        base2 = "_" + string.Join('_', base2.Chunk(8).Select(v => new string(v)));
                                    }

                                    string? type =
                                        charLiteralExpression.CompiledType is not null
                                        ? $"({charLiteralExpression.CompiledType})"
                                        : null;

                                    numbers.Append($"{type}0b{base2}\n");
                                    numbers.Append($"{type}{base10}\n");
                                    numbers.Append($"{type}0x{base16}\n");
                                    numbers.Append($"{type}'{_char}'");
                                    definitionHover = new DefinitionHover(numbers.ToString());
                                    goto scanFinish;
                                }
                            case BinaryOperatorCallExpression binaryOperatorCallExpression:
                                {
                                    if (binaryOperatorCallExpression.Reference is null
                                        && binaryOperatorCallExpression.CompiledType is not null
                                        && binaryOperatorCallExpression.Left.CompiledType is not null
                                        && binaryOperatorCallExpression.Right.CompiledType is not null)
                                    {
                                        definitionHover = new DefinitionHover($"{binaryOperatorCallExpression.CompiledType} {binaryOperatorCallExpression.Operator}({binaryOperatorCallExpression.Left.CompiledType} left, {binaryOperatorCallExpression.Right.CompiledType} right)");
                                    }
                                    break;
                                }
                            case UnaryOperatorCallExpression unaryOperatorCallExpression:
                                {
                                    if (unaryOperatorCallExpression.Reference is null
                                        && unaryOperatorCallExpression.CompiledType is not null
                                        && unaryOperatorCallExpression.Expression.CompiledType is not null)
                                    {
                                        definitionHover = new DefinitionHover($"{unaryOperatorCallExpression.CompiledType} {unaryOperatorCallExpression.Operator}({unaryOperatorCallExpression.Expression.CompiledType} value)");
                                    }
                                    break;
                                }
                        }

                        if (smallNode is IReferenceableTo referenceableTo)
                        {
                            definitionHover ??= GetDefinitionHover(referenceableTo.Reference);
                            if (referenceableTo.Reference is ILocated locatedReference)
                            {
                                docsHover ??= GetCommentDocumentation(locatedReference);
                            }
                        }
                        break;
                    default:
                        Logger.Debug($"Unknown node {node.GetType()}");
                        break;
                }
            }
        }

    scanFinish:

        StringBuilder contents = new();

        if (definitionHover is not null)
        {
            if (contents.Length > 0) contents.AppendLine("---");
            contents.AppendLine($"```{LanguageConstants.LanguageId}");
            contents.AppendLine(definitionHover.Definition);
            contents.AppendLine("```");

            if (definitionHover.Extra is not null)
            {
                if (contents.Length > 0) contents.AppendLine("---");
                contents.AppendLine(definitionHover.Extra);
            }
        }

        if (docsHover is not null)
        {
            if (contents.Length > 0) contents.AppendLine("---");
            contents.AppendLine(docsHover);
        }

        if (contents.Length == 0)
        {
            Logger.Trace($"Empty hover");
            return null;
        }

        return new Hover()
        {
            Contents = new MarkedStringsOrMarkupContent(new MarkupContent()
            {
                Kind = MarkupKind.Markdown,
                Value = contents.ToString(),
            }),
            Range = range?.ToOmniSharp(),
        };
    }
}
