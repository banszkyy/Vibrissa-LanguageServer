using System.Collections.Immutable;
using Vibrissa.Compiler;
using Vibrissa.Parsing;
using Vibrissa.Tokens;

namespace Vibrissa.LanguageServer.DocumentManagers;

sealed partial class DocumentVibrissa : DocumentBase
{
    public DocumentVibrissa(DocumentUri uri, string? content, string languageId, Documents app) : base(uri, content, languageId, app)
    {
        Tokens = ImmutableArray<Token>.Empty;
        LastAST = ParserResult.Empty;
        LastCompilerResult = CompilerResult.MakeEmpty(uri.ToUri());
    }
}
