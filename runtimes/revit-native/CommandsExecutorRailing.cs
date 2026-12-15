using Autodesk.Revit.DB;
using Bim.Core;
namespace Bim.Revit;

// railing.create (P9-20) Revit executor. Red: signatures only.
internal static partial class CommandExecutor
{
    static string QueryRailingTypes(Document d) => throw new RevitCommandException(RevitCommandCodes.CommandUnknown, "args.category", "railing types are not listed in " + d.Title);
    static WritePlan RailingWrite(Document d, RailingCreateArgs args) => throw new RevitCommandException(RevitCommandCodes.CommandUnknown, "command", "railing.create is not implemented in " + d.Title + " (" + args.Path.Count + ")");
}
