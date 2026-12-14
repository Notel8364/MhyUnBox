namespace MhyunBox.Services.BjdProxy.Native;

internal readonly record struct PeTlsInfo(ulong AddressOfCallbacks, uint AddressOfCallbacksRva, uint SizeOfZeroFill, uint Characteristics);
