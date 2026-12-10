using Vibrissa;
using Vibrissa.Compiler;
using Vibrissa.Parsing;
using OmniSharpLocation = OmniSharp.Extensions.LanguageServer.Protocol.Models.Location;

namespace Vibrissa.LanguageServer.DocumentManagers;

sealed partial class DocumentVibrissa
{
    public override async Task<IEnumerable<OmniSharpLocation>?> References(ReferenceParams e, CancellationToken cancellationToken)
    {
        await AwaitForCompilation(Version, RecompileLevel.Light, cancellationToken).ConfigureAwait(false);

        SinglePosition p = e.Position.ToCool();
        List<OmniSharpLocation> result = new();

        void AddReferences(IReferenceable definition)
        {
            switch (definition)
            {
                case CompiledVariableDefinition v: result.Add(new Vibrissa.Location(v.Definition.Identifier.Position, v.Definition.File).ToOmniSharp()); break;
                case CompiledFunctionDefinition v: result.Add(new Vibrissa.Location(v.Definition.Identifier.Position, v.Definition.File).ToOmniSharp()); break;
                case CompiledGeneralFunctionDefinition v: result.Add(new Vibrissa.Location(v.Definition.Identifier.Position, v.Definition.File).ToOmniSharp()); break;
                case CompiledOperatorDefinition v: result.Add(new Vibrissa.Location(v.Definition.Identifier.Position, v.Definition.File).ToOmniSharp()); break;
                case CompiledAlias v: result.Add(new Vibrissa.Location(v.Definition.Identifier.Position, v.Definition.File).ToOmniSharp()); break;
                case CompiledEnum v: result.Add(new Vibrissa.Location(v.Definition.Identifier.Position, v.Definition.File).ToOmniSharp()); break;
                case CompiledEnumMember v: result.Add(new Vibrissa.Location(v.Definition.Identifier.Position, v.Definition.File).ToOmniSharp()); break;
                case CompiledField v: result.Add(new Vibrissa.Location(v.Definition.Identifier.Position, v.Definition.File).ToOmniSharp()); break;
                case CompiledVariableConstant v: result.Add(new Vibrissa.Location(v.Definition.Identifier.Position, v.Definition.File).ToOmniSharp()); break;
                default:
                    Logger.Warn($"Reference definition not implemented: {definition.GetType().Name}");
                    break;
            }
            foreach (Reference reference in definition.GetReferences().DistinctBy(v => v.SourceLocation))
            {
                result.Add(reference.SourceLocation.ToOmniSharp());
            }
        }

        if (LastCompilerResult.GetFunctionAt(Uri, p, out CompiledFunctionDefinition? function))
        {
            AddReferences(function);
        }
        else if (LastCompilerResult.GetGeneralFunctionAt(Uri, p, out CompiledGeneralFunctionDefinition? generalFunction))
        {
            AddReferences(generalFunction);
        }
        else if (LastCompilerResult.GetOperatorAt(Uri, p, out CompiledOperatorDefinition? @operator))
        {
            AddReferences(@operator!);
        }
        else if (LastCompilerResult.GetStructAt(Uri, p, out CompiledStruct? @struct))
        {
            AddReferences(@struct!);
        }
        else if (LastCompilerResult.GetAliasAt(Uri, p, out var alias))
        {
            AddReferences(alias!);
        }
        else if (LastCompilerResult.GetEnumAt(Uri, p, out var @enum))
        {
            AddReferences(@enum!);
        }
        else if (LastCompilerResult.GetEnumMemberAt(Uri, p, out var enumMember))
        {
            AddReferences(enumMember!);
        }
        else if (LastCompilerResult.GetFieldAt(Uri, p, out var field))
        {
            AddReferences(field!);
        }
        else if (LastAST.GetTypeInstanceAt(p, out var typeInstance, out var compiledType))
        {
            GetDeepestTypeInstance(ref typeInstance, ref compiledType, p);
            Logger.Info(typeInstance);
            Logger.Info(compiledType);
            if (compiledType is AliasType aliasType)
            {
                AddReferences(aliasType.Definition!);
            }
            else if (compiledType is EnumType enumType)
            {
                AddReferences(enumType.Definition!);
            }
            else if (compiledType is StructType structType)
            {
                AddReferences(structType.Struct!);
            }
        }
        else if (LastAST.GetStatementAt(p, out var statement))
        {
            Logger.Info($"{statement.GetType().Name} {statement}");
            if (statement is IReferenceableTo referenceableTo)
            {
                if (referenceableTo.Reference is IReferenceable referenceable)
                {
                    AddReferences(referenceable);
                }
                else if (referenceableTo.Reference is StatementCompiler.FunctionQueryResult<CompiledFunctionDefinition> v)
                {
                    AddReferences(v.Function);
                }
            }
            else if (statement is IReferenceable referenceable)
            {
                AddReferences(referenceable);
            }
        }

        return result;
    }
}
