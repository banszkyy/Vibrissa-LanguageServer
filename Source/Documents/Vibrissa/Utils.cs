using System.Collections.Immutable;
using System.Text;
using Vibrissa;
using Vibrissa.Compiler;
using Vibrissa.Parsing.AST;
using Vibrissa.Source;
using Vibrissa.Tokens;

namespace Vibrissa.LanguageServer.DocumentManagers;

sealed partial class DocumentVibrissa
{
    string? GetCommentDocumentation(ILocated definition)
        => GetCommentDocumentation(definition, out string? result) ? result : null;

    bool GetCommentDocumentation(ILocated definition, [NotNullWhen(true)] out string? result)
        => GetCommentDocumentation(definition.Location.Position.Range.Start, definition.Location.File, out result);

    bool GetCommentDocumentation(SinglePosition position, Uri? file, [NotNullWhen(true)] out string? result)
    {
        result = null;

        if (file is null) return false;

        ImmutableArray<Token> tokens;

        if (Documents.TryGet(file, out DocumentBase? document) &&
            document is DocumentVibrissa documentVibrissa)
        {
            tokens = documentVibrissa.Tokens;
        }
        else
        {
            ParsedFile f = LastCompilerResult.RawTokens.FirstOrDefault(v => v.File == file);
            if (f.File is null)
            {
                Logger.Warn($"Couldn't get comment documentation for {file}:{position.ToReadable()} (file not found)");
                return false;
            }
            tokens = f.Tokens.Tokens;
        }

        if (tokens.IsDefault)
        {
            Logger.Warn($"Couldn't get comment documentation for {file}:{position.ToReadable()} (file not tokenized)");
            return false;
        }

        for (int i = tokens.Length - 1; i >= 0; i--)
        {
            Token token = tokens[i];
            if (token.Position.Range.Start >= position) continue;

            if (token.TokenType == TokenType.CommentMultiline)
            {
                StringBuilder parsedResult = new();
                string[] lines = token.Content.Split('\n');
                for (int j = 0; j < lines.Length; j++)
                {
                    string line = lines[j];
                    line = line.Trim();
                    if (line.StartsWith('*')) line = line[1..];
                    line = line.TrimStart();
                    parsedResult.AppendLine(line);
                }

                result = parsedResult.ToString();
                return true;
            }
            else if (token.TokenType == TokenType.Comment)
            {
                result = token.Content.Trim();
                return true;
            }

            break;
        }

        //Logger.Warn($"Couldn't get comment documentation for {file}:{position.ToStringMin()} (no comments found)");
        return false;
    }

    static void GetDeepestTypeInstance(ref TypeInstance type1, ref GeneralType type2, SinglePosition position)
    {
        switch (type1)
        {
            case TypeInstanceSimple simpleType:
                {
                    if (simpleType.TemplateArguments is not null)
                    {
                        if (type2.Is(out StructType? structType) &&
                            structType.Struct.Definition.Template is not null)
                        {
                            for (int i = 0; i < simpleType.TemplateArguments.Arguments.Length; i++)
                            {
                                TemplateArgumentExpression item = simpleType.TemplateArguments.Arguments[i];
                                CompiledTemplateArgument item2 = structType.TemplateArguments[structType.Struct.Definition.Template.Parameters[i].Identifier.Content];
                                if (item is not TemplateArgumentExpressionType item0) return;
                                if (item2 is not CompiledTemplateArgumentType item20) return;
                                if (item.Position.Range.Contains(position))
                                {
                                    type1 = item0.Value;
                                    type2 = item20.Value;
                                    GetDeepestTypeInstance(ref type1, ref type2, position);
                                    return;
                                }
                            }
                        }
                    }

                    break;
                }
            case TypeInstancePointer pointerType:
                {
                    if (!type2.Is(out PointerType? pointerType2)) return;

                    if (pointerType.To.Position.Range.Contains(position))
                    {
                        type1 = pointerType.To;
                        type2 = pointerType2.To;
                        GetDeepestTypeInstance(ref type1, ref type2, position);
                        return;
                    }

                    break;
                }
            case TypeInstanceReference referenceType:
                {
                    if (!type2.Is(out ReferenceType? referenceType2)) return;

                    if (referenceType.To.Position.Range.Contains(position))
                    {
                        type1 = referenceType.To;
                        type2 = referenceType2.To;
                        GetDeepestTypeInstance(ref type1, ref type2, position);
                        return;
                    }

                    break;
                }
            case TypeInstanceStackArray arrayType:
                {
                    if (!type2.Is(out ArrayType? arrayType2)) return;

                    if (arrayType.StackArrayOf.Position.Range.Contains(position))
                    {
                        type1 = arrayType.StackArrayOf;
                        type2 = arrayType2.Of;
                        GetDeepestTypeInstance(ref type1, ref type2, position);
                        return;
                    }

                    break;
                }
            case TypeInstanceFunction functionType:
                {
                    if (!type2.Is(out FunctionType? functionType2)) return;
                    if (functionType2.Parameters.Length != functionType.FunctionParameterTypes.Length) return;

                    if (functionType.FunctionReturnType.Position.Range.Contains(position))
                    {
                        type1 = functionType.FunctionReturnType;
                        type2 = functionType2.ReturnType;
                        GetDeepestTypeInstance(ref type1, ref type2, position);
                        return;
                    }

                    for (int i = 0; i < functionType.FunctionParameterTypes.Length; i++)
                    {
                        if (functionType.FunctionParameterTypes[i].Position.Range.Contains(position))
                        {
                            type1 = functionType.FunctionParameterTypes[i];
                            type2 = functionType2.Parameters[i];
                            GetDeepestTypeInstance(ref type1, ref type2, position);
                            return;
                        }
                    }

                    break;
                }
            default:
                break;
        }
    }

    static TypeInstance GetDeepestTypeInstance(TypeInstance type, SinglePosition position)
    {
        switch (type)
        {
            case TypeInstanceSimple simpleType:
                {
                    if (simpleType.TemplateArguments is not null)
                    {
                        for (int i = 0; i < simpleType.TemplateArguments.Arguments.Length; i++)
                        {
                            TemplateArgumentExpression item = simpleType.TemplateArguments.Arguments[i];
                            if (item is not TemplateArgumentExpressionType w) break;
                            if (item.Position.Range.Contains(position))
                            {
                                return GetDeepestTypeInstance(w.Value, position);
                            }
                        }
                    }

                    break;
                }
            case TypeInstancePointer pointerType:
                {
                    if (pointerType.To.Position.Range.Contains(position))
                    {
                        return GetDeepestTypeInstance(pointerType.To, position);
                    }

                    break;
                }
            case TypeInstanceReference referenceType:
                {
                    if (referenceType.To.Position.Range.Contains(position))
                    {
                        return GetDeepestTypeInstance(referenceType.To, position);
                    }

                    break;
                }
            case TypeInstanceStackArray arrayType:
                {
                    if (arrayType.StackArrayOf.Position.Range.Contains(position))
                    {
                        return GetDeepestTypeInstance(arrayType.StackArrayOf, position);
                    }

                    break;
                }
            case TypeInstanceFunction functionType:
                {
                    if (functionType.FunctionReturnType.Position.Range.Contains(position))
                    {
                        return GetDeepestTypeInstance(functionType.FunctionReturnType, position);
                    }

                    for (int i = 0; i < functionType.FunctionParameterTypes.Length; i++)
                    {
                        if (functionType.FunctionParameterTypes[i].Position.Range.Contains(position))
                        {
                            return GetDeepestTypeInstance(functionType.FunctionParameterTypes[i], position);
                        }
                    }

                    break;
                }
            default:
                break;
        }

        return type;
    }

    bool GetTypeInstanceAt(SinglePosition position, bool includeStatements, [NotNullWhen(true)] out TypeInstance? result)
    {
        result = null;

        foreach (TypeInstance type in
            // Functions
            LastAST.Functions
                .SelectMany(v => v.Parameters.Parameters.Select(v => v.Type).Append(v.Type))

            // Operators
            .Append(
                LastAST.Operators
                .SelectMany(v => v.Parameters.Parameters.Select(v => v.Type).Append(v.Type))
            )

            // Fields
            .Append(
                LastAST.Structs.SelectMany(v => v.Fields).Select(v => v.Type)
            )

            // Methods
            .Append(
                LastAST.Structs.SelectMany(v => v.Functions.Append(v.Operators))
                .SelectMany(v => v.Parameters.Parameters.Select(v => v.Type).Append(v.Type))
            )

            // General functions
            .Append(
                LastAST.Structs.SelectMany(v => v.GeneralFunctions)
                .SelectMany(v => v.Parameters.Parameters.Select(v => v.Type))
            )

            // Aliases
            .Append(LastAST.AliasDefinitions.Select(v => v.Value))

            // Enums
            .Append(LastAST.EnumDefinitions.Where(v => v.Type is not null).Select(v => v.Type!)))
        {
            if (!type.Position.Range.Contains(position)) continue;
            result = GetDeepestTypeInstance(type, position);
            return true;
        }

        if (includeStatements)
        {
            if (LastAST.GetStatementAt(position, out Statement? statement))
            {
                foreach (ISmallNode item in StatementWalker.EnumerateNodes(statement, StatementWalkerFilter.At(position)))
                {
                    Logger.Debug($"Statement on cursor: {item.GetType().Name} {item}");
                    if (item is not TypeInstance type) continue;
                    result = type;
                }

                if (result is not null && result.Position.Range.Contains(position))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
