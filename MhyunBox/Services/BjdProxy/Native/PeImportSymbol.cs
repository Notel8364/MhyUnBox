namespace MhyunBox.Services.BjdProxy.Native;

internal readonly record struct PeImportSymbol(string? Name, ushort Ordinal, bool ByOrdinal, uint IatRva);
