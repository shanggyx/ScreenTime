using System.IO;

namespace ScreenTime {
// Shared by new installations and the update payload. Actual chosen directories
// come from the local storage catalog, never from the release or source tree.
internal static class StorageDefaults {
    internal static readonly string DataRoot=Path.Combine(@"F:\","UserData");
    internal static readonly string Home=Path.Combine(DataRoot,"ScreenTime");
}
}
