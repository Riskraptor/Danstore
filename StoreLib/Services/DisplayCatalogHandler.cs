
using StoreLib.Models;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace StoreLib.Services
{
    public class DisplayCatalogHandler
    {
        private readonly MSHttpClient _httpClient;

        public DisplayCatalogModel ProductListing { get; internal set; }
        public Exception Error { get; internal set; } 
        internal Uri ConstructedUri { get; set; }
        public DCatEndpoint SelectedEndpoint; 
        public DisplayCatalogResult Result { get; internal set; }
        public DeviceFamily DeviceFamily; 
        public DCatSearch SearchResult { get; internal set; }
        public string ID;
        public Locale SelectedLocale;
        public bool IsFound = false;


        public DisplayCatalogHandler(DCatEndpoint SelectedEndpoint, Locale Locale)
        {
            //Adds needed headers for MS related requests. See MS_httpClient.cs
            this._httpClient = new MSHttpClient();

            this.SelectedEndpoint = SelectedEndpoint;
            this.SelectedLocale = Locale;
        }

        public static DisplayCatalogHandler ProductionConfig()
        {
            return new DisplayCatalogHandler(DCatEndpoint.Production, new Locale(Market.US, Lang.en, true));
        }


        /// <summary>
        /// Returns an IList of Uris containing the direct download links for the product's apps and dependacies. (if it has any). 
        /// </summary>
        /// <returns>IList of Direct File URLs</returns>
        public async Task<IList<PackageInstance>> GetPackagesForProductAsync(string MSAToken = null)
        {
            // Security: Validate all nested properties to prevent NullReferenceException
            if (ProductListing?.Product == null)
                throw new InvalidOperationException("ProductListing or Product is null. Query DCAT first.");
            
            if (ProductListing.Product.DisplaySkuAvailabilities == null || 
                ProductListing.Product.DisplaySkuAvailabilities.Count == 0)
                throw new InvalidOperationException("No DisplaySkuAvailabilities found for this product.");
            
            var sku = ProductListing.Product.DisplaySkuAvailabilities[0]?.Sku;
            if (sku == null)
                throw new InvalidOperationException("Sku is null in first DisplaySkuAvailability.");
            
            var properties = sku.Properties;
            if (properties == null)
                throw new InvalidOperationException("Sku Properties is null.");
            
            var fulfillmentData = properties.FulfillmentData;
            if (fulfillmentData == null)
                throw new InvalidOperationException("FulfillmentData is null.");
            
            var wuCategoryId = fulfillmentData.WuCategoryId;
            if (string.IsNullOrWhiteSpace(wuCategoryId))
                throw new InvalidOperationException("WuCategoryId is null or empty.");
            
            string xml = await FE3Handler.SyncUpdatesAsync(wuCategoryId, MSAToken);
            IList<string> RevisionIDs;
            IList<string> PackageNames;
            IList<string> UpdateIDs;
            IList<long> FileSizes;
            IList<string> FileDigests;
            
            FE3Handler.ProcessUpdateIDs(xml, out RevisionIDs, out PackageNames, out UpdateIDs, out FileSizes, out FileDigests);
            IList<PackageInstance> PackageInstances = await FE3Handler.GetPackageInstancesAsync(xml);
            IList<Uri> Files = await FE3Handler.GetFileUrlsAsync(UpdateIDs, RevisionIDs, MSAToken);
            
            // Null checks for safety
            PackageInstances = PackageInstances ?? new List<PackageInstance>();
            Files = Files ?? new List<Uri>();
            FileSizes = FileSizes ?? new List<long>();
            FileDigests = FileDigests ?? new List<string>();
            UpdateIDs = UpdateIDs ?? new List<string>();
            
            // Re-match instances to sizes/files based on order or some ID if possible. 
            // Currently assuming 1:1 mapping based on order in original implementation.
            
            for(int i = 0; i < PackageInstances.Count && i < Files.Count; i++)
            {
                var package = PackageInstances[i];
                package.PackageUri = Files[i];
                package.UpdateId = UpdateIDs[i];
                if (i < FileSizes.Count) package.SizeInBytes = FileSizes[i];
                if (i < FileDigests.Count) package.FileDigest = FileDigests[i];
            }

            // User Requirement: "USE THAT CHECKING SYSTEM" - Verify Size/Type via HEAD request
            await EnrichPackagesWithHeadRequestsAsync(PackageInstances);
            
            return PackageInstances;
        }

        private async Task EnrichPackagesWithHeadRequestsAsync(IList<PackageInstance> packages)
        {
            // Null check for safety
            if (packages == null || packages.Count == 0)
                return;
            
            // Performance: Add overall timeout and reduce concurrency to prevent CDN throttling
            using var enrichmentCts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var semaphore = new System.Threading.SemaphoreSlim(4); // Reduced from 6 to 4
            var tasks = new List<Task>();
            
            foreach (var pkg in packages)
            {
                if (pkg.PackageUri == null) continue;
                var currentPkg = pkg; // Capture for closure

                tasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        await semaphore.WaitAsync(enrichmentCts.Token);
                        try
                        {
                            // Per-request timeout: 5 seconds (reduced from default)
                            using var linkedCts = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(
                                enrichmentCts.Token,
                                new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(5)).Token);
                            
                            using var request = new HttpRequestMessage(HttpMethod.Head, currentPkg.PackageUri);
                            var response = await _httpClient.SendAsync(request, linkedCts.Token);
                            
                            if (response.IsSuccessStatusCode && response.Content != null)
                            {
                                // Null check for Content headers
                                if (response.Content.Headers != null)
                                {
                                    if (response.Content.Headers.ContentLength.HasValue)
                                    {
                                        currentPkg.SizeInBytes = response.Content.Headers.ContentLength.Value;
                                    }

                                    // Try to get filename from Content-Disposition
                                    string filename = null;
                                    if (response.Content.Headers.ContentDisposition != null && 
                                        !string.IsNullOrEmpty(response.Content.Headers.ContentDisposition.FileName))
                                    {
                                        filename = response.Content.Headers.ContentDisposition.FileName.Replace("\"", "");
                                    }
                                    // Fallback to URL segment
                                    else if (currentPkg.PackageUri != null)
                                    {
                                        filename = System.IO.Path.GetFileName(currentPkg.PackageUri.LocalPath);
                                    }

                                    if (!string.IsNullOrEmpty(filename))
                                    {
                                        // Extract Extension
                                        string ext = System.IO.Path.GetExtension(filename).TrimStart('.').ToUpperInvariant();
                                        if (!string.IsNullOrEmpty(ext))
                                        {
                                            currentPkg.RawPackageType = ext;
                                        }

                                        // Extract Version from filename (e.g. Name_1.2.3.4_Arch)
                                        var versionMatch = System.Text.RegularExpressions.Regex.Match(filename, @"_(\d+\.\d+\.\d+\.\d+)_");
                                        if (versionMatch.Success)
                                        {
                                            if (Version.TryParse(versionMatch.Groups[1].Value, out Version v))
                                            {
                                                currentPkg.Version = v;
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        finally
                        {
                            semaphore.Release();
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        // Timeout - skip this package
                        _httpClient.Logger.Log(Microsoft.Extensions.Logging.LogLevel.Information,
                            "HEAD enrichment timed out for {PackageUri}", currentPkg.PackageUri);
                    }
                    catch (Exception ex)
                    {
                        // Surface HEAD failures as Warning so they're visible to operators.
                        // Previously this was `catch {}` which made CDN issues completely invisible.
                        _httpClient.Logger.Log(Microsoft.Extensions.Logging.LogLevel.Warning, ex,
                            "HEAD enrichment failed for {PackageUri}", currentPkg.PackageUri);
                    }
                }));
            }
            
            try
            {
                await Task.WhenAll(tasks);
            }
            catch (OperationCanceledException)
            {
                // Overall timeout reached - some packages may not be enriched
                _httpClient.Logger.Log(Microsoft.Extensions.Logging.LogLevel.Information, "Package HEAD enrichment timed out after 15s");
            }
        }

        /// <summary>
        /// Queries DisplayCatalog for the provided ID. The resulting possibly found product is reflected in DisplayCatalogHandlerInstance.ProductListing. If the product isn't found, that variable will be null, check IsFound and Result.
        /// The provided Auth Token is also sent allowing for flighted or sandboxed listings. The resulting possibly found product is reflected in DisplayCatalogHandlerInstance.ProductListing. If the product isn't found, that variable will be null, check IsFound and Res
        /// </summary>
        /// <param name="ID">The ID, type specified in DCatHandler Instance.</param>
        /// <param name="IDType">Type of ID being passed.</param>
        /// <param name="AuthenticationToken"></param>
        /// <returns></returns>
        public async Task QueryDCATAsync(string ID, IdentiferType IDType = IdentiferType.ProductID, string AuthenticationToken = null) //Optional Authentication Token used for Sandbox and Flighting Queries.
        {
            this.ID = ID;
            this.ConstructedUri = Utilities.UriHelpers.CreateAlternateDCatUri(SelectedEndpoint, ID, IDType, SelectedLocale);
            Result = new DisplayCatalogResult(); //We need to clear the result incase someone queries a product, then queries a not found one, the wrong product will be returned.
            HttpResponseMessage httpResponse = new HttpResponseMessage();
            HttpRequestMessage httpRequestMessage;
            //We need to build the request URL based on the requested EndPoint;
            httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, ConstructedUri);

            if (!String.IsNullOrEmpty(AuthenticationToken))
            {
                httpRequestMessage.Headers.TryAddWithoutValidation("Authentication", AuthenticationToken);
            }

            try
            {
                httpResponse = await _httpClient.SendAsync(httpRequestMessage, new System.Threading.CancellationToken());
            }
            catch (TaskCanceledException)
            {
                Result = DisplayCatalogResult.TimedOut;
            }
            if (httpResponse.IsSuccessStatusCode)
            {
                string content = await httpResponse.Content.ReadAsStringAsync();
                Result = DisplayCatalogResult.Found;
                IsFound = true;
                ProductListing = DisplayCatalogModel.FromJson(content);
                
                // FIX: Alternate ID queries (PackageFamilyName, ContentId, etc.) return Products[] instead of Product
                // If Product is null but Products array has items, use the first product
                if (ProductListing.Product == null && ProductListing.Products != null && ProductListing.Products.Count > 0)
                {
                    ProductListing.Product = ProductListing.Products[0];
                }
            }
            else if (httpResponse.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                Result = DisplayCatalogResult.NotFound;
            }
            else
            {
                throw new Exception($"Failed to query DisplayCatalog Endpoint: {SelectedEndpoint.ToString()} Status Code: {httpResponse.StatusCode} Returned Data: {await httpResponse.Content.ReadAsStringAsync()}");
            }
        }

        /// <summary>
        ///  
        /// </summary>
        /// <param name="Query">The raw search query</param>
        /// <param name="DeviceFamily">The wanted DeviceFamily, only supported apps/games will be returned</param>
        /// <returns>Instance of DCatSearch, containing the returned products.</returns>
        public async Task<DCatSearch> SearchDCATAsync(string Query, DeviceFamily deviceFamily)
        {
            HttpResponseMessage httpResponse = new HttpResponseMessage();
            HttpRequestMessage httpRequestMessage;
            switch (deviceFamily)
            {
                case DeviceFamily.Desktop:
                    httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, $"{Utilities.TypeHelpers.EnumToSearchUri(SelectedEndpoint)}{Query}&productFamilyNames=apps,games&platformDependencyName=Windows.Desktop");
                    httpResponse = await _httpClient.SendAsync(httpRequestMessage, new System.Threading.CancellationToken());
                    break;
                case DeviceFamily.Xbox:
                    httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, $"{Utilities.TypeHelpers.EnumToSearchUri(SelectedEndpoint)}{Query}&productFamilyNames=apps,games&platformDependencyName=Windows.Xbox");
                    httpResponse = await _httpClient.SendAsync(httpRequestMessage, new System.Threading.CancellationToken());
                    break;
                case DeviceFamily.Universal:
                    httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, $"{Utilities.TypeHelpers.EnumToSearchUri(SelectedEndpoint)}{Query}&productFamilyNames=apps,games&platformDependencyName=Windows.Universal");
                    httpResponse = await _httpClient.SendAsync(httpRequestMessage, new System.Threading.CancellationToken());
                    break;
                case DeviceFamily.Mobile:
                    httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, $"{Utilities.TypeHelpers.EnumToSearchUri(SelectedEndpoint)}{Query}&productFamilyNames=apps,games&platformDependencyName=Windows.Mobile");
                    httpResponse = await _httpClient.SendAsync(httpRequestMessage, new System.Threading.CancellationToken());
                    break;
                case DeviceFamily.HoloLens:
                    httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, $"{Utilities.TypeHelpers.EnumToSearchUri(SelectedEndpoint)}{Query}&productFamilyNames=apps,games&platformDependencyName=Windows.Holographic");
                    httpResponse = await _httpClient.SendAsync(httpRequestMessage, new System.Threading.CancellationToken());
                    break;
                case DeviceFamily.IotCore:
                    httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, $"{Utilities.TypeHelpers.EnumToSearchUri(SelectedEndpoint)}{Query}&productFamilyNames=apps,games&platformDependencyName=Windows.Iot");
                    httpResponse = await _httpClient.SendAsync(httpRequestMessage, new System.Threading.CancellationToken());
                    break;
                case DeviceFamily.ServerCore:
                    httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, $"{Utilities.TypeHelpers.EnumToSearchUri(SelectedEndpoint)}{Query}&productFamilyNames=apps,games&platformDependencyName=Windows.Server");
                    httpResponse = await _httpClient.SendAsync(httpRequestMessage, new System.Threading.CancellationToken());
                    break;
                case DeviceFamily.Andromeda:
                    httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, $"{Utilities.TypeHelpers.EnumToSearchUri(SelectedEndpoint)}{Query}&productFamilyNames=apps,games&platformDependencyName=Windows.8828080");
                    httpResponse = await _httpClient.SendAsync(httpRequestMessage, new System.Threading.CancellationToken());
                    break;
                case DeviceFamily.WCOS:
                    httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, $"{Utilities.TypeHelpers.EnumToSearchUri(SelectedEndpoint)}{Query}&productFamilyNames=apps,games&platformDependencyName=Windows.Core");
                    httpResponse = await _httpClient.SendAsync(httpRequestMessage, new System.Threading.CancellationToken());
                    break;
            }
            if (httpResponse.IsSuccessStatusCode)
            {
                string content = await httpResponse.Content.ReadAsStringAsync();
                Result = DisplayCatalogResult.Found;
                DCatSearch dcatSearch = DCatSearch.FromJson(content);
                return dcatSearch;
            }
            else
            {
                throw new Exception($"Failed to search DisplayCatalog: {DeviceFamily.ToString()} Status Code: {httpResponse.StatusCode} Returned Data: {await httpResponse.Content.ReadAsStringAsync()}");
            }
        }
        
        public async Task<List<Addon>> GetAddonsForProductAsync()
        {
            if(this.IsFound == false)
            {
                throw new Exception("Can not search for addons on a non-existant product.");
            }
            
            List<Addon> ProductAddons = new List<Addon>();
            
            // Check if MarketProperties and RelatedProducts exist
            if (this.ProductListing?.Product?.MarketProperties == null || 
                this.ProductListing.Product.MarketProperties.Count == 0)
            {
                return ProductAddons; // Return empty list if no market properties
            }
            
            var relatedProducts = this.ProductListing.Product.MarketProperties[0].RelatedProducts;
            
            if (relatedProducts == null || relatedProducts.Count == 0)
            {
                return ProductAddons; // Return empty list if no related products
            }
            
            // Iterate through each related product and fetch its details
            foreach(dynamic AddonData in relatedProducts)
            {
                try
                {
                    // Extract the product ID from the dynamic object
                    string productId = AddonData.RelatedProductId?.ToString();
                    
                    if (string.IsNullOrEmpty(productId))
                    {
                        continue; // Skip if we can't get a product ID
                    }
                    
                    // Create a new handler to query the addon product
                    DisplayCatalogHandler addonHandler = new DisplayCatalogHandler(
                        this.SelectedEndpoint, 
                        this.SelectedLocale
                    );
                    
                    // Query the addon product details
                    await addonHandler.QueryDCATAsync(productId, IdentiferType.ProductID);
                    
                    if (addonHandler.IsFound && addonHandler.ProductListing != null)
                    {
                        // Extract product kind and display name
                        string productKindStr = addonHandler.ProductListing.Product.ProductKind ?? "Application";
                        ProductKind productKind = ProductKind.Application;
                        
                        // Parse the product kind enum
                        if (Enum.TryParse(productKindStr, true, out ProductKind parsedKind))
                        {
                            productKind = parsedKind;
                        }
                        
                        // Get the display name from localized properties
                        string displayName = "Unknown";
                        if (addonHandler.ProductListing.Product.LocalizedProperties != null &&
                            addonHandler.ProductListing.Product.LocalizedProperties.Count > 0)
                        {
                            displayName = addonHandler.ProductListing.Product.LocalizedProperties[0].ProductTitle ?? "Unknown";
                        }
                        
                        // Create and add the addon
                        Addon addon = new Addon(productId, productKind, displayName);
                        ProductAddons.Add(addon);
                    }
                }
                catch (Exception ex)
                {
                    // Log error but continue processing other addons
                    System.Diagnostics.Debug.WriteLine($"Failed to fetch addon: {ex.Message}");
                    // Don't throw - we want to continue processing other addons
                }
            }
            
            return ProductAddons;
        }
    }

    
}
