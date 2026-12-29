using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace FloatDesk
{
    [DataContract]
    internal sealed class ReleaseInfo
    {
        const string Api = "https://api.github.com/repos/Whitesoak/FloatDesk/releases/latest";
        const string Releases = "https://github.com/Whitesoak/FloatDesk/releases/";
        public static readonly Version Current = new Version(typeof(ReleaseInfo).Assembly.GetName().Version.ToString(3));

        [DataMember(Name="tag_name", IsRequired=true)] public string Tag { get; private set; }
        [DataMember(Name="draft", IsRequired=true)] bool Draft { get; set; }
        [DataMember(Name="prerelease", IsRequired=true)] bool Prerelease { get; set; }
        [DataMember(Name="body")] public string Notes { get; private set; }
        [DataMember(Name="assets")] Asset[] Assets { get; set; }

        [DataContract]
        sealed class Asset
        {
            [DataMember(Name="name")] public string Name { get; set; }
            [DataMember(Name="size")] public int Size { get; set; }
            [DataMember(Name="digest")] public string Digest { get; set; }
            [DataMember(Name="browser_download_url")] public string Url { get; set; }
        }

        public Version Number { get; private set; }
        public string Page { get { return Releases + "tag/" + Tag; } }
        public string Hash { get; private set; }
        public int Size { get; private set; }
        public bool CanInstall { get { return Number > Current && Hash != null; } }
        string DownloadUrl { get { return Releases + "download/" + Tag + "/FloatDesk.exe"; } }

        internal static ReleaseInfo Parse(byte[] json)
        {
            ReleaseInfo info;
            using (var source = new MemoryStream(json))
                info = (ReleaseInfo)new DataContractJsonSerializer(typeof(ReleaseInfo)).ReadObject(source);
            Version number;
            if (info == null || info.Draft || info.Prerelease || String.IsNullOrEmpty(info.Tag) ||
                info.Tag.Length > 32 || !Version.TryParse(info.Tag.Substring(1),out number) ||
                number.Build < 0 || number.Revision >= 0 || info.Tag != "v" + number)
                throw new InvalidDataException("无效的稳定版信息");
            info.Number = number;
            var exe = (info.Assets ?? new Asset[0]).FirstOrDefault(a => a != null && a.Name == "FloatDesk.exe");
            if (exe != null && exe.Url == info.DownloadUrl && exe.Size > 0 && exe.Size <= 32*1024*1024 &&
                Regex.IsMatch(exe.Digest ?? "",@"\Asha256:[0-9a-fA-F]{64}\z"))
            {
                info.Hash = exe.Digest.Substring(7);
                info.Size = exe.Size;
            }
            return info;
        }

        public static ReleaseInfo Latest()
        {
            return Parse(Fetch(new Uri(Api),512*1024,false));
        }

        public byte[] Download(CancellationToken cancel = default(CancellationToken))
        {
            if (Hash == null) throw new InvalidDataException();
            return Fetch(new Uri(DownloadUrl),Size,true,cancel);
        }

        // Neither tag metadata nor redirects may select an arbitrary download host.
        internal static bool AssetLocation(Uri url)
        {
            return url.IsAbsoluteUri && url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort &&
                url.UserInfo.Length == 0 && (url.Host == "release-assets.githubusercontent.com" ||
                url.Host == "objects.githubusercontent.com" || url.Host == "github.com");
        }

        static byte[] Fetch(Uri url,int limit,bool binary,CancellationToken cancel = default(CancellationToken))
        {
            using (var timeout = new CancellationTokenSource(binary ? 60000 : 15000))
            for (int attempt=0;attempt<4;attempt++)
            {
                cancel.ThrowIfCancellationRequested();
                var request = (HttpWebRequest)WebRequest.Create(url);
                request.Method = "GET";
                request.UserAgent = "FloatDesk/" + Current;
                request.Accept = binary ? "application/octet-stream" : "application/vnd.github+json";
                request.AllowAutoRedirect = false;
                request.Timeout = request.ReadWriteTimeout = 15000;
                request.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
                using (timeout.Token.Register(request.Abort))
                using (cancel.Register(request.Abort))
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    int status = (int)response.StatusCode;
                    if (binary && status >= 300 && status < 400)
                    {
                        Uri next;
                        if (!Uri.TryCreate(response.Headers["Location"],UriKind.Absolute,out next) || !AssetLocation(next))
                            throw new InvalidDataException();
                        url = next;
                        continue;
                    }
                    if (status != 200 || response.ContentLength > limit) throw new InvalidDataException();
                    using (var stream = response.GetResponseStream())
                    using (var data = new MemoryStream())
                    {
                        var buffer = new byte[16384];
                        int read;
                        while ((read=stream.Read(buffer,0,buffer.Length))>0)
                        {
                            if (data.Length+read>limit) throw new InvalidDataException();
                            data.Write(buffer,0,read);
                        }
                        return data.ToArray();
                    }
                }
            }
            throw new InvalidDataException();
        }
    }
}
