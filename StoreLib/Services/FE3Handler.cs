
using StoreLib.Models;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Web;
using System.Xml;
using Newtonsoft.Json;


namespace StoreLib.Services
{
    public static class FE3Handler
    {
        // Shared so FE3 calls reuse connections and log through the host logger.
        private static MSHttpClient _httpClient => MSHttpClient.Shared;

        /// <summary>
        /// Reads an FE3 response body, throwing a descriptive HttpRequestException
        /// (with upstream status + body preview) on non-success instead of letting
        /// an HTML error page crash the XML parser with a misleading exception.
        /// </summary>
        private static async Task<string> ReadFE3ResponseAsync(HttpResponseMessage httpResponse)
        {
            string body = await httpResponse.Content.ReadAsStringAsync();
            if (!httpResponse.IsSuccessStatusCode)
            {
                string preview = body.Length > 200 ? body.Substring(0, 200) : body;
                throw new HttpRequestException($"FE3 endpoint returned HTTP {(int)httpResponse.StatusCode}: {preview}");
            }
            return body;
        }

        // StoreLib's public device token, used unless STORELIB_MSA_TOKEN supplies
        // another (with or without the surrounding <Device> element).
        private const string DefaultMsaToken = "<Device>dAA9AEUAdwBBAHcAQQBzAE4AMwBCAEEAQQBVADEAYgB5AHMAZQBtAGIAZQBEAFYAQwArADMAZgBtADcAbwBXAHkASAA3AGIAbgBnAEcAWQBtAEEAQQBMAGoAbQBqAFYAVQB2AFEAYwA0AEsAVwBFAC8AYwBDAEwANQBYAGUANABnAHYAWABkAGkAegBHAGwAZABjADEAZAAvAFcAeQAvAHgASgBQAG4AVwBRAGUAYwBtAHYAbwBjAGkAZwA5AGoAZABwAE4AawBIAG0AYQBzAHAAVABKAEwARAArAFAAYwBBAFgAbQAvAFQAcAA3AEgAagBzAEYANAA0AEgAdABsAC8AMQBtAHUAcgAwAFMAdQBtAG8AMABZAGEAdgBqAFIANwArADQAcABoAC8AcwA4ADEANgBFAFkANQBNAFIAbQBnAFIAQwA2ADMAQwBSAEoAQQBVAHYAZgBzADQAaQB2AHgAYwB5AEwAbAA2AHoAOABlAHgAMABrAFgAOQBPAHcAYQB0ADEAdQBwAFMAOAAxAEgANgA4AEEASABzAEoAegBnAFQAQQBMAG8AbgBBADIAWQBBAEEAQQBpAGcANQBJADMAUQAvAFYASABLAHcANABBAEIAcQA5AFMAcQBhADEAQgA4AGsAVQAxAGEAbwBLAEEAdQA0AHYAbABWAG4AdwBWADMAUQB6AHMATgBtAEQAaQBqAGgANQBkAEcAcgBpADgAQQBlAEUARQBWAEcAbQBXAGgASQBCAE0AUAAyAEQAVwA0ADMAZABWAGkARABUAHoAVQB0AHQARQBMAEgAaABSAGYAcgBhAGIAWgBsAHQAQQBUAEUATABmAHMARQBGAFUAYQBRAFMASgB4ADUAeQBRADgAagBaAEUAZQAyAHgANABCADMAMQB2AEIAMgBqAC8AUgBLAGEAWQAvAHEAeQB0AHoANwBUAHYAdAB3AHQAagBzADYAUQBYAEIAZQA4AHMAZwBJAG8AOQBiADUAQQBCADcAOAAxAHMANgAvAGQAUwBFAHgATgBEAEQAYQBRAHoAQQBYAFAAWABCAFkAdQBYAFEARQBzAE8AegA4AHQAcgBpAGUATQBiAEIAZQBUAFkAOQBiAG8AQgBOAE8AaQBVADcATgBSAEYAOQAzAG8AVgArAFYAQQBiAGgAcAAwAHAAUgBQAFMAZQBmAEcARwBPAHEAdwBTAGcANwA3AHMAaAA5AEoASABNAHAARABNAFMAbgBrAHEAcgAyAGYARgBpAEMAUABrAHcAVgBvAHgANgBuAG4AeABGAEQAbwBXAC8AYQAxAHQAYQBaAHcAegB5AGwATABMADEAMgB3AHUAYgBtADUAdQBtAHAAcQB5AFcAYwBLAFIAagB5AGgAMgBKAFQARgBKAFcANQBnAFgARQBJADUAcAA4ADAARwB1ADIAbgB4AEwAUgBOAHcAaQB3AHIANwBXAE0AUgBBAFYASwBGAFcATQBlAFIAegBsADkAVQBxAGcALwBwAFgALwB2AGUATAB3AFMAawAyAFMAUwBIAGYAYQBLADYAagBhAG8AWQB1AG4AUgBHAHIAOABtAGIARQBvAEgAbABGADYASgBDAGEAYQBUAEIAWABCAGMAdgB1AGUAQwBKAG8AOQA4AGgAUgBBAHIARwB3ADQAKwBQAEgAZQBUAGIATgBTAEUAWABYAHoAdgBaADYAdQBXADUARQBBAGYAZABaAG0AUwA4ADgAVgBKAGMAWgBhAEYASwA3AHgAeABnADAAdwBvAG4ANwBoADAAeABDADYAWgBCADAAYwBZAGoATAByAC8ARwBlAE8AegA5AEcANABRAFUASAA5AEUAawB5ADAAZAB5AEYALwByAGUAVQAxAEkAeQBpAGEAcABwAGgATwBQADgAUwAyAHQANABCAHIAUABaAFgAVAB2AEMAMABQADcAegBPACsAZgBHAGsAeABWAG0AKwBVAGYAWgBiAFEANQA1AHMAdwBFAD0AJgBwAD0A</Device>";

        private static readonly String _msaToken = LoadMsaToken();

        private static string LoadMsaToken()
        {
            var configured = Environment.GetEnvironmentVariable("STORELIB_MSA_TOKEN")?.Trim();
            if (string.IsNullOrEmpty(configured)) return DefaultMsaToken;
            return configured.StartsWith("<Device>", StringComparison.Ordinal) ? configured : $"<Device>{configured}</Device>";
        }

        /// <summary>
        /// Returns raw xml containing various (Revision, Update, Package) IDs and info.
        /// </summary>
        /// <param name="WuCategoryID"></param>
        /// <returns></returns>
        public static async Task<string> SyncUpdatesAsync(string WuCategoryID, string MSAToken = null)
        {
            HttpContent httpContent = new StringContent(String.Format(GetResourceTextFile("WUIDRequest.xml"), await GetCookieAsync(), WuCategoryID, MSAToken ?? _msaToken), Encoding.UTF8, "application/soap+xml"); //Load in the Xml for this FE3 request and format it a cookie and the provided WuCategoryID.
            HttpRequestMessage httpRequest = new HttpRequestMessage();
            httpRequest.RequestUri = Endpoints.FE3CRDelivery;
            httpRequest.Content = httpContent;
            httpRequest.Method = HttpMethod.Post;
            HttpResponseMessage httpResponse = await _httpClient.SendAsync(httpRequest,  new System.Threading.CancellationToken());
            string content = await ReadFE3ResponseAsync(httpResponse);
            content = HttpUtility.HtmlDecode(content);
            return content;
        }

        public static async Task<IList<PackageInstance>> GetPackageInstancesAsync(string WuCategoryID, string MSAToken)
        {
            HttpContent httpContent = new StringContent(String.Format(GetResourceTextFile("WUIDRequest.xml"), await GetCookieAsync(), WuCategoryID, MSAToken ?? _msaToken), Encoding.UTF8, "application/soap+xml"); //Load in the Xml for this FE3 request and format it a cookie and the provided WuCategoryID.
            HttpRequestMessage httpRequest = new HttpRequestMessage();
            httpRequest.RequestUri = Endpoints.FE3CRDelivery;
            httpRequest.Content = httpContent;
            httpRequest.Method = HttpMethod.Post;
            HttpResponseMessage httpResponse = await _httpClient.SendAsync(httpRequest, new System.Threading.CancellationToken());
            string content = await ReadFE3ResponseAsync(httpResponse);
            content = HttpUtility.HtmlDecode(content);
            return await GetPackageInstancesAsync(content);
        }

        public static async Task<IList<PackageInstance>> GetPackageInstancesAsync(string content)
        {
            IList<PackageInstance> PackageInstances = new List<PackageInstance>();
            XmlDocument doc = new XmlDocument();
            doc.LoadXml(content);
            XmlNodeList nodes = doc.GetElementsByTagName("AppxMetadata");
            foreach(XmlNode node in nodes)
            {
                if(node.Attributes.Count >= 3)
                {
                    Version version = null;
                    if (node.Attributes.GetNamedItem("Version") != null)
                    {
                        Version.TryParse(node.Attributes.GetNamedItem("Version").Value, out version);
                    }
                    string resourceId = node.Attributes.GetNamedItem("ResourceId")?.Value;
                    string rawType = node.Attributes.GetNamedItem("PackageType")?.Value;
                    
                    PackageInstance package = new PackageInstance(node.Attributes.GetNamedItem("PackageMoniker").Value, new Uri("http://test.com"), Utilities.TypeHelpers.StringToPackageType(rawType), JsonConvert.DeserializeObject<ApplicabilityBlob>(node.FirstChild.InnerText), "", version, resourceId, 0, null);
                    package.RawPackageType = rawType;
                    PackageInstances.Add(package);
                }
            }
            return PackageInstances;

        }

        /// <summary>
        /// Gets a FE3 Cookie, required for all FE3 requests.
        /// </summary>
        /// <returns>Cookie extracted from returned XML</returns>
        // The FE3 cookie is valid for a long time; caching it saves a full
        // upstream roundtrip on every packages request (it used to be
        // re-fetched every single time).
        private static string _cachedCookie;
        private static DateTime _cookieExpiresUtc = DateTime.MinValue;
        private static readonly System.Threading.SemaphoreSlim _cookieLock = new System.Threading.SemaphoreSlim(1, 1);

        public static async Task<String> GetCookieAsync() //Encrypted Cookie Data is needed for FE3 requests. It doesn't expire for a very long time but I still refresh it as the Store does.
        {
            if (_cachedCookie != null && DateTime.UtcNow < _cookieExpiresUtc)
            {
                return _cachedCookie;
            }
            await _cookieLock.WaitAsync();
            try
            {
                if (_cachedCookie != null && DateTime.UtcNow < _cookieExpiresUtc)
                {
                    return _cachedCookie;
                }
                XmlDocument doc = new XmlDocument();
                HttpContent httpContent = new StringContent(GetResourceTextFile("GetCookie.xml"), Encoding.UTF8, "application/soap+xml");//Loading the request xml from a file to keep things nice and tidy.
                HttpRequestMessage httpRequest = new HttpRequestMessage();
                httpRequest.RequestUri = Endpoints.FE3CRDelivery;
                httpRequest.Content = httpContent;
                httpRequest.Method = HttpMethod.Post;
                HttpResponseMessage httpResponse = await _httpClient.SendAsync(httpRequest, new System.Threading.CancellationToken());
                doc.LoadXml(await ReadFE3ResponseAsync(httpResponse));
                XmlNodeList xmlNodeList = doc.GetElementsByTagName("EncryptedData");
                string cookie = xmlNodeList[0].InnerText;
                _cachedCookie = cookie;
                _cookieExpiresUtc = DateTime.UtcNow.AddMinutes(30);
                return cookie;
            }
            finally
            {
                _cookieLock.Release();
            }
        }
        /// <summary>
        /// This function takes in the xml returned via SyncUpdatesAsync and parses out the Revision IDs, Package Names, and Update IDs. The resulting Update IDs and Revisions IDs are used for GetFileUrlsAsync.
        /// </summary>
        /// <param name="Xml"></param>
        /// <param name="RevisionIDs"></param>
        /// <param name="PackageNames"></param>
        /// <param name="UpdateIDs"></param>
        public static void ProcessUpdateIDs(string Xml, out IList<string> RevisionIDs, out IList<string> PackageNames, out IList<string> UpdateIDs, out IList<long> FileSizes, out IList<string> FileDigests)
        {
            XmlDocument doc = new XmlDocument();
            doc.LoadXml(Xml);
            UpdateIDs = new List<string>(); 
            PackageNames = new List<string>();
            RevisionIDs = new List<string>();
            FileSizes = new List<long>();
            FileDigests = new List<string>();
            
            XmlNodeList nodes = doc.GetElementsByTagName("SecuredFragment"); //We need to find updateIDs that actually have a File URL. Only nodes that have SecuredFragment will have an UpdateID that connects to a url. 
            foreach (XmlNode node in nodes)
            {
                // SecuredFragment -> Properties -> UpdateInfo -> Xml -> Files -> File
                // UpdateIdentity is at Properties -> UpdateIdentity
                var propertiesNode = node.ParentNode;
                var updateIdentity = propertiesNode.ParentNode.FirstChild; // UpdateIdentity
                
                string UpdateID = updateIdentity.Attributes["UpdateID"]?.Value ?? updateIdentity.Attributes[0].Value;
                string RevisionID = updateIdentity.Attributes["RevisionNumber"]?.Value ?? updateIdentity.Attributes[1].Value;
                
                UpdateIDs.Add(UpdateID);
                RevisionIDs.Add(RevisionID);
                
                // Structure: UpdateInfo -> Xml -> (Inner XML TEXT) -> Files -> File
                long size = 0;
                string digest = "";
                try
                {
                    var updateInfoNode = propertiesNode.ParentNode;
                    var xmlBlobNode = updateInfoNode.SelectSingleNode("*[local-name()='Xml']");
                    
                    if (xmlBlobNode != null)
                    {
                        // The inner text is likely a raw XML string
                        string innerXml = xmlBlobNode.InnerText;
                        XmlDocument innerDoc = new XmlDocument();
                        innerDoc.LoadXml(innerXml);
                        
                        var fileNodes = innerDoc.SelectNodes("//*[local-name()='File']");
                        if (fileNodes != null && fileNodes.Count > 0)
                        {
                            var fileNode = fileNodes[0];
                            if (fileNode.Attributes["Size"] != null)
                            {
                                long.TryParse(fileNode.Attributes["Size"].Value, out size);
                            }
                            if (fileNode.Attributes["Digest"] != null)
                            {
                                digest = fileNode.Attributes["Digest"].Value;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    // Log error for visibility but continue with fallback values
                    _httpClient.Logger.Log(Microsoft.Extensions.Logging.LogLevel.Information, ex, "Error parsing package size/digest from XML");
                }
                FileSizes.Add(size);
                FileDigests.Add(digest);
            }
        }
        /// <summary>
        /// Returns the Uris for the listing's packages. Each Uri will be for an appx or eappx. The blockmap is filtered out before returning the list.
        /// </summary>
        /// <param name="UpdateIDs"></param>
        /// <param name="RevisionIDs"></param>
        /// <returns>IList of App Package Download Uris</returns>
        public static async Task<IList<Uri>> GetFileUrlsAsync(IList<string> UpdateIDs, IList<string> RevisionIDs, string MSAToken = null)
        {
            // One SOAP roundtrip per update ID; big products have dozens.
            // Fetch them with bounded parallelism instead of strictly
            // sequentially (which took 10-60s), preserving the original
            // per-ID ordering of the combined result.
            var perIdUris = new List<Uri>[UpdateIDs.Count];
            using var gate = new System.Threading.SemaphoreSlim(4);
            var tasks = new List<Task>(UpdateIDs.Count);
            for (int i = 0; i < UpdateIDs.Count; i++)
            {
                int index = i;
                tasks.Add(Task.Run(async () =>
                {
                    await gate.WaitAsync();
                    try
                    {
                        perIdUris[index] = await GetFileUrlsForUpdateAsync(UpdateIDs[index], RevisionIDs[index], MSAToken);
                    }
                    finally
                    {
                        gate.Release();
                    }
                }));
            }
            await Task.WhenAll(tasks);

            IList<Uri> uris = new List<Uri>();
            foreach (var list in perIdUris)
            {
                if (list == null) continue;
                foreach (var uri in list) uris.Add(uri);
            }
            return uris;
        }

        private static async Task<List<Uri>> GetFileUrlsForUpdateAsync(string updateId, string revisionId, string MSAToken)
        {
            var uris = new List<Uri>();
            foreach (var location in await GetFileLocationsAsync(updateId, revisionId, MSAToken))
            {
                if (!IsBlockMapUrl(location.Url)) uris.Add(location.Url);
            }
            return uris;
        }

        /// <summary>A file URL returned for an update, with the digest of the file it serves.</summary>
        public readonly record struct FileLocation(Uri Url, string Digest);

        /// <summary>
        /// Requests the download locations for one update. The service answers
        /// with the package and its blockmap; each location carries the digest
        /// of its file, which is how the caller picks the package.
        /// </summary>
        public static async Task<IReadOnlyList<FileLocation>> GetFileLocationsAsync(string updateId, string revisionId, string MSAToken = null)
        {
            var locations = new List<FileLocation>();
            HttpContent httpContent = new StringContent(String.Format(GetResourceTextFile("FE3FileUrl.xml"), updateId, revisionId, MSAToken ?? _msaToken), Encoding.UTF8, "application/soap+xml");//Loading the request xml from a file to keep things nice and tidy.
            HttpRequestMessage httpRequest = new HttpRequestMessage();
            httpRequest.RequestUri = Endpoints.FE3CRDeliverySecured;
            httpRequest.Content = httpContent;
            httpRequest.Method = HttpMethod.Post;
            HttpResponseMessage httpResponse = await _httpClient.SendAsync(httpRequest, new System.Threading.CancellationToken());
            XmlDocument doc = new XmlDocument();
            doc.LoadXml(await ReadFE3ResponseAsync(httpResponse));
            foreach (XmlNode node in doc.GetElementsByTagName("FileLocation"))
            {
                string url = null, digest = null;
                foreach (XmlNode child in node.ChildNodes)
                {
                    if (child.LocalName == "Url") url = child.InnerText?.Trim();
                    else if (child.LocalName == "FileDigest") digest = child.InnerText?.Trim();
                }
                if (!string.IsNullOrEmpty(url) && Uri.TryCreate(url, UriKind.Absolute, out var uri))
                {
                    locations.Add(new FileLocation(uri, digest));
                }
            }
            return locations;
        }

        // The blockmap's URL is the bare file path (always 99 characters); the
        // package's URL carries signed query parameters.
        private static bool IsBlockMapUrl(Uri url) => url.OriginalString.Length == 99;

        /// <summary>
        /// Picks the package URL out of an update's locations: the one whose
        /// digest matches the file metadata, otherwise the first that isn't
        /// the blockmap.
        /// </summary>
        public static Uri SelectPackageUrl(IReadOnlyList<FileLocation> locations, string expectedDigest)
        {
            if (locations == null || locations.Count == 0) return null;
            if (!string.IsNullOrEmpty(expectedDigest))
            {
                foreach (var location in locations)
                {
                    if (string.Equals(location.Digest, expectedDigest, StringComparison.Ordinal)) return location.Url;
                }
            }
            foreach (var location in locations)
            {
                if (!IsBlockMapUrl(location.Url)) return location.Url;
            }
            return null;
        }

        /// <summary>
        /// Internal function used to read premade xml. 
        /// </summary>
        /// <param name="filename"></param>
        /// <returns></returns>
        private static string GetResourceTextFile(string filename)
        {
            string result = string.Empty;

            using (Stream stream = Assembly.GetExecutingAssembly().
                       GetManifestResourceStream("StoreLib.Xml." + filename))
            {
                using (StreamReader sr = new StreamReader(stream))
                {
                    result = sr.ReadToEnd();
                }
            }
            return result;
        }





    }

}
