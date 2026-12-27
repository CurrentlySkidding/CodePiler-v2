using System.Collections;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using dnlib.DotNet;

namespace CodePiler.Core.Emulation;

// only stuff in this list ever touches the real framework. no files, no network, no processes.
static class BclBridge
{
    static readonly Dictionary<string, Type> allowed = new();

    static BclBridge()
    {
        Type[] types =
        [
            typeof(object), typeof(string), typeof(char), typeof(bool), typeof(byte), typeof(sbyte), typeof(short), typeof(ushort),
            typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal), typeof(IntPtr), typeof(UIntPtr),
            typeof(Math), typeof(Convert), typeof(BitConverter), typeof(Buffer), typeof(Array), typeof(Random), typeof(StringComparison),
            typeof(Volatile), typeof(Interlocked),
            typeof(Encoding), typeof(UTF8Encoding), typeof(UnicodeEncoding), typeof(ASCIIEncoding), typeof(UTF32Encoding), typeof(StringBuilder),
            typeof(Stream), typeof(MemoryStream), typeof(BinaryReader), typeof(BinaryWriter), typeof(StringReader), typeof(TextReader), typeof(SeekOrigin),
            typeof(DeflateStream), typeof(GZipStream), typeof(BrotliStream), typeof(CompressionMode),
            typeof(CryptoStream), typeof(CryptoStreamMode), typeof(ICryptoTransform), typeof(SymmetricAlgorithm), typeof(HashAlgorithm), typeof(CipherMode), typeof(PaddingMode),
            typeof(Aes), typeof(DES), typeof(TripleDES), typeof(RC2), typeof(Rijndael), typeof(MD5), typeof(SHA1), typeof(SHA256), typeof(SHA384), typeof(SHA512),
            typeof(HMACSHA1), typeof(HMACSHA256), typeof(HMACMD5), typeof(DeriveBytes), typeof(Rfc2898DeriveBytes), typeof(PasswordDeriveBytes), typeof(KeyedHashAlgorithm),
            typeof(List<>), typeof(Dictionary<,>), typeof(Stack<>), typeof(Queue<>), typeof(HashSet<>), typeof(Hashtable), typeof(ArrayList),
            typeof(IList), typeof(ICollection), typeof(IEnumerable), typeof(IEnumerator), typeof(IDictionary),
            typeof(IList<>), typeof(ICollection<>), typeof(IEnumerable<>), typeof(IEnumerator<>), typeof(IDictionary<,>), typeof(KeyValuePair<,>),
            typeof(IDisposable), typeof(ICloneable), typeof(Enumerable), typeof(CharEnumerator), typeof(Nullable<>),
            typeof(System.Globalization.CultureInfo), typeof(System.Globalization.NumberStyles), typeof(IFormatProvider)
        ];
        foreach (var t in types) allowed[t.FullName] = t;

        // these are all different classes on old framework, same math tho
        void Alias(string name, Type t) => allowed["System.Security.Cryptography." + name] = t;
#pragma warning disable SYSLIB0021, SYSLIB0022
        Alias("AesManaged", typeof(AesManaged));
        Alias("AesCryptoServiceProvider", typeof(AesCryptoServiceProvider));
        Alias("RijndaelManaged", typeof(RijndaelManaged));
        Alias("DESCryptoServiceProvider", typeof(DESCryptoServiceProvider));
        Alias("TripleDESCryptoServiceProvider", typeof(TripleDESCryptoServiceProvider));
        Alias("MD5CryptoServiceProvider", typeof(MD5CryptoServiceProvider));
        Alias("SHA1CryptoServiceProvider", typeof(SHA1CryptoServiceProvider));
        Alias("SHA1Managed", typeof(SHA1Managed));
        Alias("SHA256Managed", typeof(SHA256Managed));
        Alias("SHA512Managed", typeof(SHA512Managed));
#pragma warning restore
    }

    public static Type Find(TypeSig sig)
    {
        sig = sig.RemovePinnedAndModifiers();
        switch (sig)
        {
            case null:
                return null;
            case SZArraySig arr:
                return Find(arr.Next)?.MakeArrayType();
            case ByRefSig br:
                return Find(br.Next)?.MakeByRefType();
            case GenericInstSig gi:
                var open = Find(gi.GenericType);
                var args = gi.GenericArguments.Select(a => Find(a) ?? typeof(object)).ToArray();
                return open == null ? null : open.MakeGenericType(args);
        }
        if (sig is TypeDefOrRefSig { TypeDef: { } own })
        {
            if (own.IsEnum) return Find(own.GetEnumUnderlyingType());
            if (allowed.TryGetValue(own.FullName, out var bcl) && own.Module.IsCoreLibraryModule == true) return bcl;
            return null;
        }
        return allowed.GetValueOrDefault(sig.ReflectionFullName);
    }

    public static MethodBase FindMethod(IMethod m, Type owner, Func<TypeSig, TypeSig> resolve)
    {
        var sig = m.MethodSig;
        const BindingFlags all = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;

        IEnumerable<MethodBase> pool = m.Name == ".ctor"
            ? owner.GetConstructors()
            : owner.GetMember(m.Name, MemberTypes.Method, all).Cast<MethodBase>();
        if (owner.IsInterface)
            pool = pool.Concat(owner.GetInterfaces().SelectMany(i => i.GetMethods()).Where(x => x.Name == m.Name));

        foreach (var c in pool)
        {
            var cand = c;
            var ps = cand.GetParameters();
            if (ps.Length != sig.Params.Count || cand.IsStatic == sig.HasThis) continue;

            if (m is MethodSpec spec && cand is MethodInfo { IsGenericMethodDefinition: true } gm)
            {
                var targs = spec.GenericInstMethodSig.GenericArguments.Select(a => Find(resolve(a))).ToArray();
                if (targs.Any(t => t == null) || targs.Length != gm.GetGenericArguments().Length) continue;
                try { cand = gm.MakeGenericMethod(targs); } catch { continue; }
                ps = cand.GetParameters();
            }
            else if (cand.IsGenericMethodDefinition) continue;

            bool ok = true;
            for (int i = 0; i < ps.Length && ok; i++)
            {
                var want = Find(resolve(sig.Params[i]));
                ok = want == ps[i].ParameterType || (want == null && ps[i].ParameterType == typeof(object));
            }
            if (ok) return cand;
        }
        return null;
    }
}
