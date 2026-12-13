namespace MhyunBox.Services.BjdProxy.Native;

internal readonly record struct PeRelocationBlock(uint PageRva, ushort[] Entries);
