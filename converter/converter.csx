#load "src/ConvertException.csx"
#load "src/Vcdiff.csx"
#load "src/ModFile.csx"
#load "src/PortApk.csx"
#load "src/Gml.csx"
#load "src/TextDiff.csx"
#load "src/AssetNames.csx"
#load "src/EnumShift.csx"
#load "src/ModCode.csx"
#load "src/FontMaps.csx"
#load "src/TextureCopier.csx"
#load "src/AssetCopier.csx"
#load "src/RoomCopier.csx"
#load "src/CodeImporter.csx"
#load "src/Converter.csx"

using System;
using System.IO;

string Setting(string name)
{
    return Environment.GetEnvironmentVariable(name);
}

string output = Setting("PT_OUT");
var converter = new Converter(Setting("PT_APK"), Setting("PT_ORG"));
try
{
    converter.Convert(Setting("PT_MOD"), output, Setting("PT_NAME"));
    foreach (string warning in converter.Warnings)
    {
        Console.WriteLine(warning);
    }
    Console.WriteLine($"Done: {Path.GetFileName(output)} ({new FileInfo(output).Length / 1048576.0:0.0} MB)");
}
catch (ConvertException error)
{
    Console.WriteLine(error.Message);
}
