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

    static string? GetTypeHover(GeneralType type) => type switch
    {
        AliasType v => GetAliasHover(v.Definition),
        EnumType v => GetEnumHover(v.Definition),
        UnresolvedTemplateType v => $"(template parameter) {v.Identifier}",
        StructType v => GetStructHover(v.Struct),
        _ => null,
    };
    static string? GetTypeHover(CompiledTypeExpression type) => type switch
    {
        CompiledAliasTypeExpression v => GetAliasHover(v.Definition),
        CompiledEnumTypeExpression v => GetEnumHover(v.Definition),
        CompiledUnresolvedTemplateTypeExpression v => $"(template parameter) {v.Identifier}",
        CompiledStructTypeExpression v => GetStructHover(v.Struct),
        _ => null,
    };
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
            foreach (var f in LastCompilerResult.Functions)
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
        foreach (var f in LastCompilerResult.Functions)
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
                foreach (var w in Enum.GetValues<FunctionFlags>())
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
    static string GetStructHover(CompiledStruct @struct) => $"{string.Join(null, StatementExtensions.GetVisibleModifiers(@struct.Definition.Modifiers).Select(v => $"{v} "))}{DeclarationKeywords.Struct} {@struct.Identifier}";
    static string GetStructHover(StructDefinition @struct) => $"{string.Join(null, StatementExtensions.GetVisibleModifiers(@struct.Modifiers).Select(v => $"{v} "))}{DeclarationKeywords.Struct} {@struct.Identifier}";
    static string GetAliasHover(CompiledAlias alias) => $"{string.Join(null, StatementExtensions.GetVisibleModifiers(alias.Definition.Modifiers).Select(v => $"{v} "))}{DeclarationKeywords.Alias} {alias.Identifier} = {alias.Value}";
    static string GetEnumHover(CompiledEnum @enum) => $"{string.Join(null, StatementExtensions.GetVisibleModifiers(@enum.Definition.Modifiers).Select(v => $"{v} "))}{DeclarationKeywords.Enum} {@enum.Identifier} : {@enum.Type}";
    static string GetEnumHover(EnumDefinition @enum) => $"{string.Join(null, StatementExtensions.GetVisibleModifiers(@enum.Modifiers).Select(v => $"{v} "))}{DeclarationKeywords.Enum} {@enum.Identifier}{(@enum.Type is null ? null : $" : {@enum.Type}")}";
    static string GetEnumMemberHover(CompiledEnumMember enumMember) => $"{enumMember.Enum.Type} {enumMember.Identifier} = {enumMember.Value}";
    static string GetEnumMemberHover(EnumMemberDefinition enumMember) => $"{enumMember.Identifier} = {enumMember.Value}";
    static string GetVariableHover(CompiledVariableDefinition variable) => $"(variable) {variable.Type} {variable.Identifier}";
    static string GetConstantHover(CompiledVariableConstant variable) => $"(constant) {variable.Type} {variable.Identifier}{(variable.Value.IsNull ? "" : $" = {variable.Value.ToStringValue()}")}";
    static string GetParameterHover(CompiledParameter parameter) => $"(parameter) {string.Join(null, parameter.Definition.Modifiers.Select(v => $"{v} "))}{parameter.Type} {parameter.Identifier}{parameter.Definition.SpreadOperator}";
    static string GetParameterHover(ParameterDefinition parameter) => $"(parameter) {string.Join(null, parameter.Modifiers.Select(v => $"{v} "))}{parameter.Type} {parameter.Identifier}{parameter.SpreadOperator}";
    static string GetFieldHover(CompiledField field) => $"(field) {field.Type} {field.Context.Definition.Identifier}.{field.Identifier}";
    static string GetFieldHover(FieldDefinition field) => $"(field) {field.Type} {field.Context.Identifier}.{field.Identifier}";

    DefinitionHover? GetDefinitionHover(object? definition)
    {
        switch (definition)
        {
            case null: return null;
            case CompiledOperatorDefinition v: return GetFunctionHover(v, null);
            case CompiledFunctionDefinition v: return GetFunctionHover(v, null);
            case CompiledGeneralFunctionDefinition v: return GetFunctionHover(v, null);
            case CompiledVariableConstant v: return new DefinitionHover(GetConstantHover(v));
            case CompiledVariableDefinition v: return new DefinitionHover(GetVariableHover(v));
            case CompiledParameter v: return new DefinitionHover(GetParameterHover(v));
            case CompiledField v: return new DefinitionHover(GetFieldHover(v));
            case CompiledStruct v: return new DefinitionHover(GetStructHover(v));
            case CompiledEnum v: return new DefinitionHover(GetEnumHover(v));
            case CompiledEnumMember v: return new DefinitionHover(GetEnumMemberHover(v));
            case StatementCompiler.FunctionQueryResult<CompiledFunctionDefinition> v: return GetFunctionHover(v.Function, v.TemplateArguments);
            case StatementCompiler.FunctionQueryResult<CompiledOperatorDefinition> v: return GetFunctionHover(v.Function, v.TemplateArguments);
            case StatementCompiler.FunctionQueryResult<CompiledGeneralFunctionDefinition> v: return GetFunctionHover(v.Function, v.TemplateArguments);
            case ParameterDefinition v: return new DefinitionHover(GetParameterHover(v));
            case FieldDefinition v: return new DefinitionHover(GetFieldHover(v));
            case StructDefinition v: return new DefinitionHover(GetStructHover(v));
            default:
                Logger.Warn($"Invalid definition {definition.GetType().Name}");
                return null;
        }
    }

    public override async Task<Hover?> Hover(HoverParams e, CancellationToken cancellationToken)
    {
        SinglePosition position = e.Position.ToCool();

        Token? token = Tokens.GetTokenAt(position);

        if (token == null)
        {
            Logger.Debug($"No token at {position.ToReadable()} ({Tokens.Length})");
            return null;
        }

        Range<SinglePosition> range = token.Position.Range;

        {
            foreach (IHaveAttributes function1 in
                LastAST.Functions.Append(LastAST.Operators)
                .Append(LastAST.Structs.SelectMany(v => v.Functions.CastArray<IHaveAttributes>().Append(v.GeneralFunctions).Append(v.Operators)))
                .Append(LastAST.Structs)
                .Append(LastAST.AliasDefinitions)
                .Append(LastAST.EnumDefinitions))
            {
                foreach (AttributeDecorator attribute in function1.Attributes)
                {
                    if (attribute.Identifier.Position.Range.Contains(position))
                    {
                        string? attributeHover = attribute.Identifier.Content switch
                        {
                            AttributeConstants.MSILIncompatibleIdentifier => "Marks the function not compatible with MSIL, therefore it won't be optimized using the IL generator",
                            AttributeConstants.BuiltinIdentifier => "Marks the function as built-in, so it will be used by the compiler to generate code for syntax sugars",
                            AttributeConstants.ExposeIdentifier => "Marks the function as exposable, so it can be called from outside the interpreter",
                            AttributeConstants.ExternalIdentifier => "Marks the function as external, as it's implementation is defined outside the interpreter",
                            AttributeConstants.InternalType => "Marks the type as the default one for the specified kind of values",
                            AttributeConstants.InternalIdentifier => "Marks this constant for use by the compiler for some internal stuff",
                            _ => null,
                        };

                        if (attributeHover is not null)
                        {
                            return new Hover()
                            {
                                Contents = new MarkedStringsOrMarkupContent(new MarkupContent()
                                {
                                    Kind = MarkupKind.Markdown,
                                    Value = attributeHover,
                                }),
                                Range = attribute.Identifier.Position.Range.ToOmniSharp(),
                            };
                        }
                    }
                }
            }
        }

        string? typeHover = null;
        DefinitionHover? definitionHover = null;
        string? docsHover = null;

        if (LastCompilerResult.GetFunctionAt(Uri, position, out CompiledFunctionDefinition? function))
        {
            Logger.Debug($"Function definiton on cursor: {function}");
            definitionHover = GetFunctionHover(function, null);
            docsHover = GetCommentDocumentation(function.Definition);
        }
        else if (LastCompilerResult.GetGeneralFunctionAt(Uri, position, out CompiledGeneralFunctionDefinition? generalFunction))
        {
            Logger.Debug($"General function definiton on cursor: {generalFunction}");
            definitionHover = GetFunctionHover(generalFunction, null);
            docsHover = GetCommentDocumentation(generalFunction.Definition);
        }
        else if (LastCompilerResult.GetOperatorAt(Uri, position, out CompiledOperatorDefinition? @operator))
        {
            Logger.Debug($"Operator definiton on cursor: {@operator}");
            definitionHover = GetFunctionHover(@operator, null);
            docsHover = GetCommentDocumentation(@operator.Definition);
        }
        else if (LastCompilerResult.GetStructAt(Uri, position, out CompiledStruct? @struct))
        {
            Logger.Debug($"Struct definiton on cursor: {@struct}");
            definitionHover = new DefinitionHover(GetStructHover(@struct));
            docsHover = GetCommentDocumentation(@struct.Definition);
        }
        else if (LastCompilerResult.GetEnumAt(Uri, position, out var @enum))
        {
            Logger.Debug($"Enum definiton on cursor: {@enum}");
            definitionHover = new DefinitionHover(GetEnumHover(@enum));
            docsHover = GetCommentDocumentation(@enum.Definition);
        }
        else if (LastCompilerResult.GetEnumMemberAt(Uri, position, out var enumMember))
        {
            Logger.Debug($"Enum member definiton on cursor: {enumMember}");
            definitionHover = new DefinitionHover(GetEnumMemberHover(enumMember));
            docsHover = GetCommentDocumentation(enumMember.Definition);
        }
        else if (LastCompilerResult.GetFieldAt(Uri, position, out CompiledField? field))
        {
            Logger.Debug($"Field definiton on cursor: {field}");
            definitionHover = new DefinitionHover(GetFieldHover(field));
            docsHover = GetCommentDocumentation(field.Definition);
        }
        else if (LastCompilerResult.GetParameterDefinitionAt(Uri, position, out ParameterDefinition? parameter, out _) &&
                 parameter.Identifier.Position.Range.Contains(position))
        {
            Logger.Debug($"Parameter definiton on cursor: {parameter}");
            definitionHover = new DefinitionHover(GetParameterHover(parameter));
            docsHover = GetCommentDocumentation(parameter);
        }

        else if (LastAST.GetStructAt(position, out StructDefinition? @struct2))
        {
            Logger.Debug($"Struct definiton on cursor: {@struct}");
            definitionHover = new DefinitionHover(GetStructHover(@struct2));
            docsHover = GetCommentDocumentation(@struct2);
        }
        else if (LastAST.GetEnumAt(position, out var @enum2))
        {
            Logger.Debug($"Enum definiton on cursor: {@enum}");
            definitionHover = new DefinitionHover(GetEnumHover(@enum2));
            docsHover = GetCommentDocumentation(@enum2);
        }
        else if (LastAST.GetEnumMemberAt(position, out var enumMember1))
        {
            Logger.Debug($"Enum member definiton on cursor: {enumMember}");
            definitionHover = new DefinitionHover(GetEnumMemberHover(enumMember1));
            docsHover = GetCommentDocumentation(@enumMember1);
        }
        else if (LastAST.GetFieldAt(position, out FieldDefinition? field2))
        {
            Logger.Debug($"Field definiton on cursor: {field}");
            definitionHover = new DefinitionHover(GetFieldHover(field2));
            docsHover = GetCommentDocumentation(field2);
        }
        else if (LastAST.GetNodeAt(position, out INode? node) && node is ISmallNode smallNode)
        {
            Position checkPosition = StatementExtensions.GetInteractivePosition(smallNode);

            if (!checkPosition.Range.Contains(position))
            {
                Logger.Debug($"Node not on cursor: {smallNode.GetType().Name} {smallNode} ({checkPosition.Range.Start.ToReadable()}-{checkPosition.Range.End.ToReadable()} {position})");
            }
            else
            {
                Logger.Trace($"Node on cursor: {smallNode.GetType().Name} {smallNode}");
                range = checkPosition.Range;

                if (smallNode is IntLiteralExpression intLiteralExpression)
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
                }
                else if (smallNode is FloatLiteralExpression floatLiteralExpression)
                {
                    string? type =
                        floatLiteralExpression.CompiledType is not null
                        ? $"({floatLiteralExpression.CompiledType})"
                        : null;

                    definitionHover = new DefinitionHover($"{type}{Convert.ToString(floatLiteralExpression.Value)}");
                }
                else if (smallNode is CharLiteralExpression charLiteralExpression)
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
                }
                else if (smallNode is BinaryOperatorCallExpression binaryOperatorCallExpression
                    && binaryOperatorCallExpression.Reference is null
                    && binaryOperatorCallExpression.CompiledType is not null
                    && binaryOperatorCallExpression.Left.CompiledType is not null
                    && binaryOperatorCallExpression.Right.CompiledType is not null)
                {
                    definitionHover = new DefinitionHover($"{binaryOperatorCallExpression.CompiledType} {binaryOperatorCallExpression.Operator}({binaryOperatorCallExpression.Left.CompiledType} left, {binaryOperatorCallExpression.Right.CompiledType} right)");
                }
                else if (smallNode is UnaryOperatorCallExpression unaryOperatorCallExpression
                    && unaryOperatorCallExpression.Reference is null
                    && unaryOperatorCallExpression.CompiledType is not null
                    && unaryOperatorCallExpression.Expression.CompiledType is not null)
                {
                    definitionHover = new DefinitionHover($"{unaryOperatorCallExpression.CompiledType} {unaryOperatorCallExpression.Operator}({unaryOperatorCallExpression.Expression.CompiledType} value)");
                }
                else if (smallNode is Expression statementWithValue && statementWithValue.CompiledType is not null)
                {
                    typeHover = GetTypeHover(statementWithValue.CompiledType);
                }

                if (smallNode is IReferenceableTo referenceableTo)
                {
                    //Logger.Trace($"{referenceableTo.Reference?.GetType().Name ?? "null"} {referenceableTo.Reference}");
                    definitionHover ??= GetDefinitionHover(referenceableTo.Reference);

                    if (referenceableTo.Reference is StatementCompiler.FunctionQueryResult<CompiledFunctionDefinition> cfd)
                    {

                    }

                    if (referenceableTo.Reference is ILocated locatedReference)
                    {
                        docsHover ??= GetCommentDocumentation(locatedReference);
                    }
                }
                else
                {
                    //Logger.Trace($"{item.GetType().Name} {item}");
                }
            }
        }
        else
        {
            foreach (UsingDirective @using in LastAST.Usings)
            {
                if (new Position(@using.Path.DefaultIfEmpty(@using.Keyword)).Range.Contains(position))
                {
                    Logger.Trace($"Using definition on cursor: {@using}");
                    if (@using.CompiledUri != null)
                    { definitionHover = new DefinitionHover($"{@using.Keyword} \"{@using.CompiledUri}\""); }
                    break;
                }
            }
        }

        if (definitionHover is null
            && GetTypeInstanceAt(position, true, out TypeInstance? typeInstance))
        {
            Logger.Trace($"Type instance on cursor: {typeInstance}");
            if (typeInstance is TypeInstanceSimple typeInstanceSimple)
            {
                if (typeInstanceSimple.CompiledType is not null)
                {
                    range = typeInstanceSimple.Position.Range;
                    string? def = GetTypeHover(typeInstanceSimple.CompiledType);
                    definitionHover = def is null ? null : new DefinitionHover(def);
                }

                if (typeInstanceSimple.CompiledTypeExpression is not null)
                {
                    range = typeInstanceSimple.Position.Range;
                    string? def = GetTypeHover(typeInstanceSimple.CompiledTypeExpression);
                    definitionHover = def is null ? null : new DefinitionHover(def);
                }

                if (typeInstanceSimple.TemplateArguments is not null)
                {
                    for (int i = 0; i < typeInstanceSimple.TemplateArguments.Arguments.Length; i++)
                    {
                        TemplateArgumentExpression item = typeInstanceSimple.TemplateArguments.Arguments[i];
                        if (!item.Position.Range.Contains(position)) continue;
                        if (item.Reference is null)
                        {
                            definitionHover = new DefinitionHover($"(template parameter) ?");
                        }
                        else
                        {
                            definitionHover = new DefinitionHover($"(template parameter) {item.Reference}");
                        }
                    }
                }
            }
        }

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
        else if (typeHover is not null)
        {
            if (contents.Length > 0) contents.AppendLine("---");
            contents.AppendLine($"```{LanguageConstants.LanguageId}");
            contents.AppendLine(typeHover);
            contents.AppendLine("```");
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
            Range = range.ToOmniSharp(),
        };
    }
}
