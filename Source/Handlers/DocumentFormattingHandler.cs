namespace Vibrissa.LanguageServer.Handlers;

sealed class DocumentFormattingHandler : IDocumentFormattingHandler
{
    public async Task<TextEditContainer?> Handle(DocumentFormattingParams request, CancellationToken cancellationToken)
    {
        Logger.Debug($"[Handler] DocumentFormatting ({request.TextDocument}, {string.Join(", ", request.Options.Select(v => $"'{v.Key}'='{v.Value}'"))})");

        if (OmniSharpService.Instance?.Server == null) return null;
        if (!OmniSharpService.Instance.Documents.TryGet(request.TextDocument.Uri, out DocumentBase? document))
        {
            Logger.Warn($"Document \"{request.TextDocument}\" not found");
            return null;
        }

        try
        {
            IEnumerable<TextEdit>? result = await document.DocumentFormatting(request, cancellationToken).ConfigureAwait(false);
            if (result is null) return null;
            return new TextEditContainer(result);
        }
        catch (ServiceException error)
        {
            OmniSharpService.Instance.Server?.Window?.ShowWarning($"ServiceException: {error.Message}");
            return null;
        }
    }

    public DocumentFormattingRegistrationOptions GetRegistrationOptions(DocumentFormattingCapability capability, ClientCapabilities clientCapabilities) => new()
    {
        DocumentSelector = TextDocumentSelector.ForLanguage(Vibrissa.LanguageConstants.LanguageId),
    };
}
