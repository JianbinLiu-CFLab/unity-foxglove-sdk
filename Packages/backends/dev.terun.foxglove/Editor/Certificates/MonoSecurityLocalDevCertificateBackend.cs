// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Certificates
// Purpose: Extracted from FoxgloveLocalDevCertificateGenerator.cs (MonoSecurityLocalDevCertificateBackend).

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Unity.FoxgloveSDK.Editor
{
    /// <summary>
    /// Pure managed certificate/PFX writer backed by Unity's bundled Mono.Security assembly.
    /// Reflection keeps the SDK editor assembly independent from an explicit Mono.Security reference.
    /// </summary>
    internal sealed class MonoSecurityLocalDevCertificateBackend
    {
        private const string MonoSecurityAssemblyName = "Mono.Security";
        private const string SubjectName = "CN=Unity2Foxglove Local Dev";
        private const string X509CertificateBuilderTypeName = "Mono.Security.X509.X509CertificateBuilder";
        private const string X509CertificateTypeName = "Mono.Security.X509.X509Certificate";
        private const string X509ExtensionTypeName = "Mono.Security.X509.X509Extension";
        private const string Asn1TypeName = "Mono.Security.ASN1";
        private const string Asn1ConvertTypeName = "Mono.Security.ASN1Convert";
        private const string Pkcs12TypeName = "Mono.Security.X509.PKCS12";
        private const string BasicConstraintsTypeName = "Mono.Security.X509.Extensions.BasicConstraintsExtension";
        private const string ExtendedKeyUsageTypeName = "Mono.Security.X509.Extensions.ExtendedKeyUsageExtension";
        private const string SubjectAltNameTypeName = "Mono.Security.X509.Extensions.SubjectAltNameExtension";
        private const string KeyUsageOid = "2.5.29.15";
        private const string ServerAuthenticationOid = "1.3.6.1.5.5.7.3.1";
        private static readonly byte[] LocalDevKeyUsageDer = { 0x03, 0x02, 0x02, 0xA4 };
        private static readonly ConcurrentDictionary<string, Type> MonoSecurityTypeCache = new ConcurrentDictionary<string, Type>();
        private static readonly ConcurrentDictionary<string, PropertyInfo> PropertyCache = new ConcurrentDictionary<string, PropertyInfo>();
        private static readonly ConcurrentDictionary<string, MethodInfo[]> MethodCache = new ConcurrentDictionary<string, MethodInfo[]>();

        public FoxgloveLocalDevCertificateResult Generate(
            FoxgloveLocalDevCertificateGenerator.GenerationContext context)
        {
            using (var rsa = new RSACryptoServiceProvider(FoxgloveLocalDevCertificateGenerator.RsaKeySizeBits))
            {
                rsa.PersistKeyInCsp = false;
                var certificateDer = BuildCertificateDer(context, rsa);
                using (var transaction = FoxgloveCertificatePairTransaction.Begin(context.PfxPath, context.RootCaPath))
                {
                    WritePkcs12(transaction.PfxTempPath, certificateDer, rsa);
                    File.WriteAllText(
                        transaction.RootCaTempPath,
                        BuildPem("CERTIFICATE", certificateDer),
                        Encoding.ASCII);
                    transaction.Commit();
                }
            }

            return new FoxgloveLocalDevCertificateResult(
                context.OutputDirectory,
                context.PfxPath,
                context.RootCaPath,
                string.Empty);
        }

        private static byte[] BuildCertificateDer(
            FoxgloveLocalDevCertificateGenerator.GenerationContext context,
            RSA rsa)
        {
            var builder = CreateMonoSecurityObject(X509CertificateBuilderTypeName, (byte)3);
            SetProperty(builder, "SerialNumber", CreatePositiveSerialNumber());
            SetProperty(builder, "IssuerName", SubjectName);
            SetProperty(builder, "SubjectName", SubjectName);
            SetProperty(builder, "NotBefore", DateTime.UtcNow.AddDays(-1));
            SetProperty(builder, "NotAfter", DateTime.UtcNow.AddDays(FoxgloveLocalDevCertificateGenerator.ValidityDays));
            SetProperty(builder, "SubjectPublicKey", rsa);
            SetProperty(builder, "Hash", "SHA256");

            var extensions = GetProperty(builder, "Extensions");
            AddExtension(extensions, BuildBasicConstraintsExtension());
            AddExtension(extensions, BuildKeyUsageExtension());
            AddExtension(extensions, BuildExtendedKeyUsageExtension());
            AddExtension(extensions, BuildSubjectAltNameExtension(context));

            return (byte[])Invoke(builder, "Sign", rsa);
        }

        private static object BuildBasicConstraintsExtension()
        {
            var extension = CreateMonoSecurityObject(BasicConstraintsTypeName);
            SetProperty(extension, "CertificateAuthority", true);
            SetProperty(extension, "Critical", true);
            return extension;
        }

        private static object BuildKeyUsageExtension()
        {
            return BuildRawExtension(KeyUsageOid, true, LocalDevKeyUsageDer);
        }

        private static object BuildExtendedKeyUsageExtension()
        {
            var extension = CreateMonoSecurityObject(ExtendedKeyUsageTypeName);
            var keyPurpose = GetProperty(extension, "KeyPurpose");
            Invoke(keyPurpose, "Add", ServerAuthenticationOid);
            return extension;
        }

        private static object BuildSubjectAltNameExtension(
            FoxgloveLocalDevCertificateGenerator.GenerationContext context)
        {
            var type = RequireMonoSecurityType(SubjectAltNameTypeName);
            var constructor = type.GetConstructor(new[]
            {
                typeof(string[]),
                typeof(string[]),
                typeof(string[]),
                typeof(string[])
            });
            if (constructor == null)
                throw new NotSupportedException("Mono.Security SubjectAltNameExtension constructor is unavailable.");

            return constructor.Invoke(new object[]
            {
                Array.Empty<string>(),
                ToArray(context.DnsNames),
                ToArray(context.IpAddresses),
                Array.Empty<string>()
            });
        }

        private static void WritePkcs12(string pfxPath, byte[] certificateDer, RSA rsa)
        {
            var certificate = CreateMonoSecurityObject(X509CertificateTypeName, certificateDer);
            var pkcs12 = CreateMonoSecurityObject(Pkcs12TypeName);
            SetProperty(pkcs12, "Password", string.Empty);
            Invoke(pkcs12, "AddCertificate", certificate);
            Invoke(pkcs12, "AddPkcs8ShroudedKeyBag", rsa);
            File.WriteAllBytes(pfxPath, (byte[])Invoke(pkcs12, "GetBytes"));
        }

        private static object BuildRawExtension(string oid, bool critical, byte[] valueDer)
        {
            var sequence = CreateMonoSecurityObject(Asn1TypeName, (byte)0x30);
            Invoke(sequence, "Add", InvokeStatic(RequireMonoSecurityType(Asn1ConvertTypeName), "FromOid", oid));
            if (critical)
                Invoke(sequence, "Add", CreateMonoSecurityObject(Asn1TypeName, (byte)0x01, new byte[] { 0xFF }));
            Invoke(sequence, "Add", CreateMonoSecurityObject(Asn1TypeName, (byte)0x04, valueDer));
            return CreateMonoSecurityObject(X509ExtensionTypeName, sequence);
        }

        private static Type RequireMonoSecurityType(string fullName)
        {
            return MonoSecurityTypeCache.GetOrAdd(fullName, ResolveMonoSecurityType);
        }

        private static Type ResolveMonoSecurityType(string fullName)
        {
            var type = Type.GetType(fullName + ", " + MonoSecurityAssemblyName, false);
            if (type != null)
                return type;

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                type = assembly.GetType(fullName, false);
                if (type != null)
                    return type;
            }

            try
            {
                var assembly = Assembly.Load(MonoSecurityAssemblyName);
                type = assembly.GetType(fullName, false);
            }
            catch (Exception ex)
            {
                throw new NotSupportedException("Unity Mono.Security assembly is not available.", ex);
            }

            if (type == null)
                throw new NotSupportedException($"Unity Mono.Security type is not available: {fullName}");

            return type;
        }

        private static object CreateMonoSecurityObject(string typeName, params object[] args)
        {
            return Activator.CreateInstance(RequireMonoSecurityType(typeName), args);
        }

        private static object GetProperty(object target, string name)
        {
            return ResolveProperty(target.GetType(), name).GetValue(target, null);
        }

        private static void SetProperty(object target, string name, object value)
        {
            ResolveProperty(target.GetType(), name).SetValue(target, value, null);
        }

        private static object Invoke(object target, string name, params object[] args)
        {
            var type = target.GetType();
            var methods = ResolveMethods(type, name, BindingFlags.Public | BindingFlags.Instance);
            foreach (var method in methods)
            {
                if (method.Name == name && ParametersMatch(method.GetParameters(), args))
                    return method.Invoke(target, args);
            }

            throw new MissingMethodException(type.FullName, name);
        }

        private static object InvokeStatic(Type type, string name, params object[] args)
        {
            var methods = ResolveMethods(type, name, BindingFlags.Public | BindingFlags.Static);
            foreach (var method in methods)
            {
                if (method.Name == name && ParametersMatch(method.GetParameters(), args))
                    return method.Invoke(null, args);
            }

            throw new MissingMethodException(type.FullName, name);
        }

        private static PropertyInfo ResolveProperty(Type type, string name)
        {
            var key = type.AssemblyQualifiedName + "|" + name;
            return PropertyCache.GetOrAdd(key, _ =>
            {
                var property = type.GetProperty(name);
                if (property == null)
                    throw new MissingMethodException(type.FullName, name);
                return property;
            });
        }

        private static MethodInfo[] ResolveMethods(Type type, string name, BindingFlags flags)
        {
            var key = type.AssemblyQualifiedName + "|" + (int)flags + "|" + name;
            return MethodCache.GetOrAdd(key, _ => type.GetMethods(flags)
                .Where(method => method.Name == name)
                .ToArray());
        }

        private static bool ParametersMatch(ParameterInfo[] parameters, object[] args)
        {
            if (parameters.Length != args.Length)
                return false;

            for (var i = 0; i < parameters.Length; i++)
            {
                var parameterType = parameters[i].ParameterType;
                var nullableParameterType = Nullable.GetUnderlyingType(parameterType);
                var effectiveParameterType = nullableParameterType ?? parameterType;
                var arg = args[i];
                if (arg == null)
                {
                    if (parameterType.IsValueType && nullableParameterType == null)
                        return false;
                    continue;
                }

                var argType = arg.GetType();
                if (parameterType.IsAssignableFrom(argType))
                    continue;

                if (effectiveParameterType.IsAssignableFrom(argType))
                    continue;

                if (effectiveParameterType.IsPrimitive && argType.IsPrimitive && effectiveParameterType == argType)
                    continue;

                return false;
            }

            return true;
        }

        private static void AddExtension(object extensions, object extension)
        {
            Invoke(extensions, "Add", extension);
        }

        private static byte[] CreatePositiveSerialNumber()
        {
            var serial = new byte[16];
            using (var rng = RandomNumberGenerator.Create())
                rng.GetBytes(serial);

            serial[0] &= 0x7f;
            var anyNonZero = false;
            for (var i = 0; i < serial.Length; i++)
                anyNonZero |= serial[i] != 0;
            if (!anyNonZero)
                serial[serial.Length - 1] = 1;

            return serial;
        }

        private static string BuildPem(string label, byte[] der)
        {
            var base64 = Convert.ToBase64String(der);
            var sb = new StringBuilder();
            sb.Append("-----BEGIN ").Append(label).Append("-----\n");
            for (var i = 0; i < base64.Length; i += 64)
                sb.Append(base64.Substring(i, Math.Min(64, base64.Length - i))).Append('\n');
            sb.Append("-----END ").Append(label).Append("-----\n");
            return sb.ToString();
        }

        private static string[] ToArray(IReadOnlyList<string> values)
        {
            var result = new string[values.Count];
            for (var i = 0; i < values.Count; i++)
                result[i] = values[i];
            return result;
        }
    }
}
