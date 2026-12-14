using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace SoloUI.Analyzers;

internal sealed class PaintFileOperations(Compilation compilation)
{
    private readonly INamedTypeSymbol? _file = compilation.GetTypeByMetadataName("System.IO.File");
    private readonly INamedTypeSymbol? _directory = compilation.GetTypeByMetadataName("System.IO.Directory");
    private readonly INamedTypeSymbol? _fileStream = compilation.GetTypeByMetadataName("System.IO.FileStream");
    private readonly INamedTypeSymbol? _reader = compilation.GetTypeByMetadataName("System.IO.StreamReader");
    private readonly INamedTypeSymbol? _writer = compilation.GetTypeByMetadataName("System.IO.StreamWriter");
    private readonly INamedTypeSymbol? _fileInfo = compilation.GetTypeByMetadataName("System.IO.FileInfo");
    private readonly INamedTypeSymbol? _directoryInfo = compilation.GetTypeByMetadataName("System.IO.DirectoryInfo");
    private readonly INamedTypeSymbol? _entry = compilation.GetTypeByMetadataName("System.IO.FileSystemInfo");

    internal ISymbol? Identify(IOperation operation) => operation switch
    {
        IInvocationOperation call when AccessesFileSystem(call.TargetMethod) => call.TargetMethod,
        IObjectCreationOperation { Constructor: { } constructor } when OpensPath(constructor) => constructor,
        IPropertyReferenceOperation property when AccessesMetadata(property.Property) => property.Property,
        _ => null,
    };

    private bool AccessesMetadata(IPropertySymbol property)
    {
        var type = property.ContainingType;
        if (ControlSymbols.Same(type, _fileStream)) { return property.Name == "Length"; }
        if (ControlSymbols.Same(type, _fileInfo)) { return property.Name is "Length" or "Exists" or "IsReadOnly"; }
        if (ControlSymbols.Same(type, _directoryInfo)) { return property.Name == "Exists"; }
        return ControlSymbols.Same(type, _entry)
            && property.Name is "Exists" or "Attributes" or "CreationTime" or "CreationTimeUtc" or "LastAccessTime" or "LastAccessTimeUtc"
                or "LastWriteTime" or "LastWriteTimeUtc" or "LinkTarget" or "UnixFileMode";
    }

    private bool OpensPath(IMethodSymbol constructor) =>
        constructor.Parameters.Length > 0 && constructor.Parameters[0].Type.SpecialType == SpecialType.System_String
        && (ControlSymbols.Same(constructor.ContainingType, _fileStream)
            || ControlSymbols.Same(constructor.ContainingType, _reader)
            || ControlSymbols.Same(constructor.ContainingType, _writer));

    private bool AccessesFileSystem(IMethodSymbol method)
    {
        var type = method.ContainingType;
        if (ControlSymbols.Same(type, _file)) { return true; }
        if (ControlSymbols.Same(type, _directory))
        {
            return method.Name is not ("GetParent" or "GetDirectoryRoot" or "GetCurrentDirectory");
        }
        if (ControlSymbols.Same(type, _fileInfo))
        {
            return method.Name is "Open" or "OpenRead" or "OpenText" or "OpenWrite" or "AppendText" or "Create" or "CreateText"
                or "CopyTo" or "MoveTo" or "Replace" or "Delete" or "Encrypt" or "Decrypt";
        }
        if (ControlSymbols.Same(type, _directoryInfo))
        {
            return method.Name is "Create" or "CreateSubdirectory" or "Delete" or "MoveTo" or "GetDirectories" or "GetFiles"
                or "GetFileSystemInfos" or "EnumerateDirectories" or "EnumerateFiles" or "EnumerateFileSystemInfos";
        }
        if (ControlSymbols.Same(type, _entry)) { return method.Name is "Refresh" or "ResolveLinkTarget" or "Delete"; }
        return ControlSymbols.Same(type, _fileStream)
            && method.Name is "Read" or "ReadAsync" or "ReadByte" or "Write" or "WriteAsync" or "WriteByte"
                or "Flush" or "FlushAsync" or "CopyTo" or "CopyToAsync" or "Seek" or "SetLength";
    }
}
