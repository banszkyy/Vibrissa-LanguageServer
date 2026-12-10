using Vibrissa;
using Vibrissa.LanguageServer.DocumentManagers;
using Vibrissa.Parsing.AST;
using Vibrissa.Source;

namespace Vibrissa.LanguageServer;

sealed class Documents : ISourceProviderSync, ISourceQueryProvider, IVersionProvider
{
    readonly List<DocumentBase> _documents;
    readonly List<NotebookBase> _notebooks;

    public IReadOnlyCollection<DocumentBase> OpenedDocuments => _documents;
    public IReadOnlyCollection<NotebookBase> OpenedNotebooks => _notebooks;

    public Documents()
    {
        _documents = new List<DocumentBase>();
        _notebooks = new List<NotebookBase>();
    }

    public static DocumentBase GenerateDocument(DocumentUri uri, string? content, string? languageId, Documents documentInterface) => languageId switch
    {
        LanguageConstants.LanguageId => new DocumentVibrissa(uri, content, languageId, documentInterface),
        null => throw new ServiceException($"Language id not provided"),
        _ => throw new ServiceException($"Unknown language \"{languageId}\""),
    };

    public static NotebookBase GenerateNotebook(DocumentUri uri, string? languageId, Documents documentInterface) => languageId switch
    {
        LanguageConstants.LanguageId => new NotebookVibrissa(uri, languageId, documentInterface),
        null => throw new ServiceException($"Language id not provided"),
        _ => throw new ServiceException($"Unknown language \"{languageId}\"")
    };

    public bool TryGet(DocumentUri uri, [NotNullWhen(true)] out DocumentBase? document)
    {
        lock (_documents)
        {
            foreach (DocumentBase v in _documents)
            {
                if (v.Uri == uri)
                {
                    document = v;
                    return true;
                }
            }
        }
        document = null;
        return false;
    }

    public bool TryGetNotebook(DocumentUri uri, [NotNullWhen(true)] out NotebookBase? notebook)
    {
        lock (_notebooks)
        {
            foreach (NotebookBase v in _notebooks)
            {
                if (v.Uri == uri)
                {
                    notebook = v;
                    return true;
                }
            }
        }
        notebook = null;
        return false;
    }

    public void Remove(DocumentUri documentId)
    {
        Logger.Debug($"[Docs] Unregister ({documentId})");

        lock (_documents)
        {
            for (int i = _documents.Count - 1; i >= 0; i--)
            {
                if (_documents[i].Uri == documentId)
                {
                    _documents.RemoveAt(i);
                }
            }
        }

        lock (_notebooks)
        {
            for (int i = _notebooks.Count - 1; i >= 0; i--)
            {
                if (_notebooks[i].Uri == documentId)
                {
                    _notebooks.RemoveAt(i);
                }
            }
        }
    }

    public void RemoveDuplicates()
    {
        lock (_documents)
        {
            for (int i = _documents.Count - 1; i >= 0; i--)
            {
                for (int j = _documents.Count - 1; j >= i + 1; j--)
                {
                    if (_documents[i].Uri == _documents[j].Uri)
                    {
                        _documents.RemoveAt(i);
                    }
                }
            }
        }
    }

    public DocumentBase GetOrCreate(DocumentUri documentId, string? languageId, string? content = null)
    {
        RemoveDuplicates();

        if (TryGet(documentId, out DocumentBase? document))
        { return document; }

        Logger.Debug($"[Docs] Registering {documentId} lang:{languageId} content:{content?.Length}");

        if (documentId.Scheme == "file")
        {
            if (content is null)
            {
                string path = System.Net.WebUtility.UrlDecode(documentId.ToUri().AbsolutePath);
                if (!System.IO.File.Exists(path))
                { throw new ServiceException($"File not found: \"{path}\""); }
                content = System.IO.File.ReadAllText(path);
            }
        }

        document = GenerateDocument(documentId, content, languageId, this);
        _documents.Add(document);

        return document;
    }

    public NotebookBase GetOrCreateNotebook(DocumentUri documentId, string? languageId)
    {
        RemoveDuplicates();

        if (TryGetNotebook(documentId, out var document))
        { return document; }

        Logger.Debug($"[Docs] Register notebook ({documentId})");

        document = GenerateNotebook(documentId, languageId, this);
        _notebooks.Add(document);

        return document;
    }

    public IEnumerable<Uri> GetQuery(string requestedFile, Uri? currentFile)
    {
        if (!requestedFile.EndsWith(LanguageConstants.LanguageExtension, StringComparison.Ordinal))
        {
            requestedFile += LanguageConstants.LanguageExtension;
        }

        if (Uri.TryCreate(currentFile, requestedFile, out Uri? uri))
        {
            yield return uri;
        }
    }

    public SourceProviderResultSync TryLoad(string requestedFile, Uri? currentFile)
    {
        Uri? lastUri = null;

        foreach (Uri query in GetQuery(requestedFile, currentFile))
        {
            lastUri = query;

            foreach (DocumentBase document in _documents)
            {
                if (document.Uri != query) continue;
                if (document.Content is null)
                {
                    Logger.Debug($"[Compiler] Document provided by client (no content) ({document.DocumentUri})");
                    return SourceProviderResultSync.Error(query, "Document not loaded");
                }
                else
                {
                    Logger.Debug($"[Compiler] Document provided by client (size: {document.Content.Length} bytes) ({document.DocumentUri})");
                    return SourceProviderResultSync.Success(query, document.Content);
                }
            }
        }

        if (lastUri is not null)
        {
            return SourceProviderResultSync.NotFound(lastUri!);
        }
        else
        {
            return SourceProviderResultSync.NextHandler();
        }
    }

    public bool TryGetVersion(Uri uri, out ulong version)
    {
        version = default;

        foreach (DocumentBase document in _documents)
        {
            if (document.Uri != uri) continue;
            if (document.Content is null || !document.Version.HasValue) return false;
            version = document.Version.Value.ToULong();
        }

        return false;
    }
}
