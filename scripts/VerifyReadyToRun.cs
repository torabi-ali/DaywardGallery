using System.Reflection.PortableExecutable;

using var stream = File.OpenRead(args.Single());
using var image = new PEReader(stream);
var header = image.PEHeaders.CorHeader?.ManagedNativeHeaderDirectory;
if (header is { Size: >= 4 })
{
    var reader = image.GetSectionData(header.Value.RelativeVirtualAddress).GetReader();
    if (reader.ReadUInt32() == 0x00525452) // "RTR\0"
    {
        Console.WriteLine("Verified ReadyToRun compilation in DaywardGallery.dll.");
        return 0;
    }
}

Console.Error.WriteLine("The application assembly has no ReadyToRun header.");
return 1;
