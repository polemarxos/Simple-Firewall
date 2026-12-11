// Creates the key pair that signs Simple Firewall releases.
//
//   dotnet run tools/NewSigningKey.cs
//
// The private key is saved to your Desktop (never inside the repository). Put it in the GitHub secret
// UPDATE_SIGNING_KEY and keep an offline backup: installed copies only accept updates signed with it, so if it is
// lost, users have to download the next version by hand.
using System.Security.Cryptography;

using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "SimpleFirewall-signing-key.pem");
if (File.Exists(file))
{
    Console.WriteLine($"{file} already exists. It was not overwritten.");
    return 1;
}
File.WriteAllText(file, key.ExportPkcs8PrivateKeyPem());

Console.WriteLine($"Private key saved to: {file}");
Console.WriteLine();
Console.WriteLine("1. GitHub > Simple-Firewall > Settings > Secrets and variables > Actions > New repository secret");
Console.WriteLine("   Name:   UPDATE_SIGNING_KEY");
Console.WriteLine("   Secret: the whole content of that file (including the BEGIN/END lines)");
Console.WriteLine("2. Copy the file to a safe offline place (USB stick, password manager), then delete it from the Desktop.");
Console.WriteLine("3. Public key (safe to share, goes into Updater.vb as UpdateSigningKey):");
Console.WriteLine();
Console.WriteLine(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
return 0;
