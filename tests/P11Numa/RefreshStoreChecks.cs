#if NUMA_IDENTITY_PILOT
using System.Security.Cryptography;
using System.Text;
using Ecosystem.Identity.Client;
using Urbe.AndroidHost;

internal static class RefreshStoreChecks
{
    // Disposable in-memory keys exercise only the file lifecycle, never Android Keystore.
    internal sealed class Store(string dir, string client, Dictionary<string, byte[]> keys, Uri? issuer = null)
        : NumaRefreshStore(dir, "synthetic.numa", issuer ?? new Uri("https://issuer.invalid"), client)
    {
        protected override byte[] Encrypt(byte[] clear, bool allowCreate)
        {
            if (allowCreate && !keys.ContainsKey(Alias)) keys.Add(Alias, RandomNumberGenerator.GetBytes(32));
            using var aes = new AesGcm(keys[Alias], Tag);
            var data = new byte[Nonce + clear.Length + Tag];
            RandomNumberGenerator.Fill(data.AsSpan(0, Nonce));
            aes.Encrypt(data.AsSpan(0, Nonce), clear, data.AsSpan(Nonce, clear.Length), data.AsSpan(^Tag), Binding);
            return data;
        }
        protected override byte[] Decrypt(byte[] data)
        {
            using var aes = new AesGcm(keys[Alias], Tag);
            var clear = new byte[data.Length - Nonce - Tag];
            aes.Decrypt(data.AsSpan(0, Nonce), data.AsSpan(Nonce, clear.Length), data.AsSpan(^Tag), clear, Binding);
            return clear;
        }
        protected override void DeleteKey() => keys.Remove(Alias);

        internal string PathOnDisk(string directory) => Path.Combine(directory, Alias);
        internal void WriteLegacy(string directory, string token) =>
            File.WriteAllBytes(PathOnDisk(directory), Encrypt(Encoding.UTF8.GetBytes(token), allowCreate: true));
        internal void WriteMalformedRecord(string directory) =>
            File.WriteAllBytes(PathOnDisk(directory), Encrypt([0xFF, 1, 0, 0, 0, 0, 0x41], allowCreate: false));
    }

    public static void Run()
    {
        static void Refused(Action action)
        {
            try { action(); }
            catch (SessionException) { return; }
            throw new Exception("Expected storage failure");
        }
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var keys = new Dictionary<string, byte[]>();
            Store Open() => new(dir.FullName, "first", keys);
            var store = Open();
            var other = new Store(dir.FullName, "second", keys);
            if (store.Load() != null) throw new Exception("New vault");
            var value = Guid.NewGuid().ToString("N");
            store.Save(value);
            var path = Directory.GetFiles(dir.FullName).Single();
            if (File.ReadAllText(path).Contains(value) || Open().Load() != value || other.Load() != null)
                throw new Exception("Persistence or isolation");
            store.Save("rotated");
            other.Save("separate");
            if (Open().Load() != "rotated") throw new Exception("Rotation");
            var data = File.ReadAllBytes(path);
            data[^1] ^= 1;
            File.WriteAllBytes(path, data);
            Refused(() => store.Load());
            keys.Remove(Path.GetFileName(path));
            Refused(() => store.Load());
            Refused(() => store.Save("must not replace"));
            if (!File.ReadAllBytes(path).SequenceEqual(data)) throw new Exception("Lost envelope");
            store.Save(null);
            store.Save(null);
            if (File.Exists(path) || Open().Load() != null || other.Load() != "separate")
                throw new Exception("Wipe isolation");
            other.Save(null);
            if (keys.Count != 0 || dir.GetFiles().Length != 0) throw new Exception("Residue");
            if (!Open().MayStartBrowser) throw new Exception("New profile cannot visit SSO");
            store.RememberBrowserVisit();
            store.Save("remembered");
            store.Save(null);
            if (Open().MayStartBrowser || !other.MayStartBrowser || Open().Load() != null)
                throw new Exception("Voluntary logout would trigger SSO again");
            Console.WriteLine("PASS encrypted file lifecycle, rotation, isolation, tampering, lost key, wipe and sign-out across reopening");
        }
        finally { dir.Delete(true); }
    }

    public static void CheckSelection()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var keys = new Dictionary<string, byte[]>();
            Store Open() => new(dir.FullName, "first", keys);
            var store = Open();
            const string refresh = "legacy-test-refresh";
            const string selection = "synthetic-selection-coleção";
            store.SaveSelection(selection);
            if (keys.Count != 0 || dir.GetFiles().Length != 0 || store.Load() != null)
                throw new Exception("Selection created a credential before login");
            store.WriteLegacy(dir.FullName, refresh);
            if (Open().Load() != refresh || Open().LoadSelection() != null)
                throw new Exception("Legacy token was not read independently of selection");
            store.SaveSelection(selection);
            if (Open().Load() != refresh || Open().LoadSelection() != selection || keys.Count != 1 ||
                Encoding.UTF8.GetString(File.ReadAllBytes(store.PathOnDisk(dir.FullName))).Contains(selection))
                throw new Exception("Selection was not sealed with the original credential");
            store.Save("rotated");
            if (Open().Load() != "rotated" || Open().LoadSelection() != selection || keys.Count != 1 ||
                new Store(dir.FullName, "second", keys).LoadSelection() != null)
                throw new Exception("Rotation lost selection or leaked it across profiles");
            store.SaveSelection(null);
            if (Open().Load() != "rotated" || Open().LoadSelection() != null)
                throw new Exception("Clearing selection removed or replaced the token");
            store.SaveSelection(selection);
            store.WriteMalformedRecord(dir.FullName);
            try
            {
                _ = Open().Load();
                throw new Exception("Malformed selection record was accepted as a token");
            }
            catch (SessionException) { }
            store.Save(null); // An invalid record can still be erased.
            store.Save("new-test-refresh");
            store.SaveSelection(selection);
            store.Save(null);
            Open().SaveSelection(selection);
            if (keys.Count != 0 || dir.GetFiles().Length != 0 || Open().Load() != null ||
                Open().LoadSelection() != null)
                throw new Exception("A delayed selection recreated local session state after logout");
            Console.WriteLine("PASS encrypted selection, legacy read, rotation, profile isolation and logout");
        }
        finally { dir.Delete(true); }
    }

}
#endif
