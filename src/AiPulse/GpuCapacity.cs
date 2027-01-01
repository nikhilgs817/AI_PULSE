using System.Text.RegularExpressions;

namespace AiPulse;

// How much memory a model can use on this graphics card. A GPU built into the processor (Ryzen AI Max, Radeon 890M, Intel
// Iris) reports only the small part the BIOS reserves as its own memory, but runs models in the computer's memory too.
public static class GpuCapacity
{
    static readonly Regex BuiltIn=new(@"Radeon(\(TM\))?\s+(\d{3,4}[MS]|Graphics|RX Vega \d+ Graphics)|Ryzen|Iris|UHD Graphics|Arc(\(TM\))?\s+(\d+[VT]|Graphics)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    // Less than this is a reserved part, not a card anyone runs models on. Linux gives no product name to go by.
    const double SmallestCard=3;

    static double? Value(IReadOnlyDictionary<string,double?> v,string id)=>v.TryGetValue(id,out var x)?x:null;

    public static bool SharesMemory(IReadOnlyDictionary<string,double?> v,string gpu)=>
        Value(v,"gpu.local.total") is double own&&(own<SmallestCard||BuiltIn.IsMatch(gpu??""));

    // The most a model could take. With shared memory that is all of it: Windows' own limit for the shared part is lower
    // than what Ollama really reaches there. Null when the card's memory isn't known.
    public static double? ForModels(IReadOnlyDictionary<string,double?> v,string gpu)
    {
        if(Value(v,"gpu.local.total") is not double own)return null;
        return !SharesMemory(v,gpu)?own:own+Math.Max(Value(v,"ram.total")??0,Value(v,"gpu.shared.total")??0);
    }
}
