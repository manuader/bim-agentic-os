using Autodesk.Revit.DB;
using Bim.Core;
namespace Bim.Revit;

// element.array (P9-21) Revit executor. Red: signature only.
internal static partial class CommandExecutor
{
    static WritePlan ArrayPlan(Document d, ElementArrayArgs args) => throw new RevitCommandException(RevitCommandCodes.CommandUnknown, "command", "element.array is not implemented in " + d.Title + " (" + args.Count + ")");
}
