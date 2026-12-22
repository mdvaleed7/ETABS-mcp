using ETABSv1;
using OptiStruct.Application.Audit;
using OptiStruct.Etabs.Gateway;
using OptiStruct.Etabs.Transport;
using System.Security.Cryptography;
class Program
{
 [STAThread]
 static int Main(string[] args)
 {
  try {
   if(args.Length!=2)throw new ArgumentException("Expected exact disposable EDB path and SHA256.");
   string expected=Path.GetFullPath(args[0]);
   string sha=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(expected)));
   if(!sha.Equals(args[1],StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Test EDB hash doesn't match.");
   cHelper helper=new Helper();
   cOAPI etabs=helper.GetObject("CSI.ETABS.API.ETABSObject");
   cSapModel model=etabs.SapModel;
   // First and only initial model read is the exact typed filename match.
   string actual=Path.GetFullPath(model.GetModelFilename(true));
   if(!actual.Equals(expected,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Unexpected active model; refusing all other reads.");
   using var t=new WindowsEtabsComTransport();
   t.AttachInProcessSapModel(model,typeof(cSapModel),"ReadOnlySyntheticQA");
   using var gateway=new EtabsApiGateway(t,new AuditLogger());
   var snapshot=gateway.CaptureModelSnapshotAsync().GetAwaiter().GetResult();
   var s=snapshot.Summary;
   Console.WriteLine($"PATH={s.Connection.ModelFilePath} version={s.Connection.EtabsVersion} units={s.Connection.PresentUnits} locked={s.Connection.IsModelLocked}");
   Console.WriteLine($"STORIES={s.StoryCount} GRIDS={s.GridSystemCount} JOINTS={s.JointCount} FRAMES={s.FrameCount} AREAS={s.AreaCount} CASES={s.LoadCaseCount}");
   foreach(var w in s.Warnings)Console.WriteLine("WARNING: "+w);
   if(s.JointCount!=2 || s.FrameCount!=1 || s.AreaCount!=0 || s.LoadCaseCount!=5 || s.Warnings.Count!=0)
    throw new InvalidOperationException("Expected exact synthetic inventory, zero read warnings.");
   if(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(expected)))!=sha)throw new InvalidOperationException("Test file hash changed.");
   Console.WriteLine("PASS typed native-compatible transport and full snapshot; exact model file unchanged; no model edits.");
   return 0;
  }catch(Exception e){Console.Error.WriteLine(e);return 1;}
 }
}

