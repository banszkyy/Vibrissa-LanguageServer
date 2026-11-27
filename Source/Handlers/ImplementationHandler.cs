namespace Vibrissa.LanguageServer.Handlers;

sealed class ImplementationHandler : IImplementationHandler
{
    public async Task<LocationOrLocationLinks?> Handle(ImplementationParams request, CancellationToken cancellationToken)
    {
        Logger.Debug($"[Handler] Implementation ({request.TextDocument}:{request.Position.ToReadable()})");

        if (OmniSharpService.Instance?.Server == null) return null;
        if (!OmniSharpService.Instance.Documents.TryGet(request.TextDocument.Uri, out DocumentBase? document))
        {
            Logger.Warn($"Document \"{request.TextDocument}\" not found");
            return null;
        }

        try
        {
            return await document.GotoImplementation(request, cancellationToken).ConfigureAwait(false);
        }
        catch (ServiceException error)
        {
            OmniSharpService.Instance.Server?.Window?.ShowWarning($"ServiceException: {error.Message}");
            return null;
        }
    }

    public ImplementationRegistrationOptions GetRegistrationOptions(ImplementationCapability capability, ClientCapabilities clientCapabilities) => new()
    {
        DocumentSelector = TextDocumentSelector.ForLanguage(Vibrissa.LanguageConstants.LanguageId),
    };
}
