using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using StoreLib.Services;
using StoreLib.Models;
using StoreLib.Utilities;
using System.Linq;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCors();
builder.Services.AddMemoryCache();
builder.Services.AddResponseCompression();

var app = builder.Build();

// SECURITY: Strict Middleware (Shared Secret)
app.Use(async (context, next) =>
{
    // Check for Shared Secret (Anti-Spoofing) - Case Insensitive Check
    if (context.Request.Headers.TryGetValue("X-DanStore-Secret", out var secret) || 
        context.Request.Headers.TryGetValue("x-danstore-secret", out secret))
    {
        if (secret == "DanStore_Secure_Token_2026_X9Z")
        {
            await next(); // Authorized Proxy/Dev
            return;
        }
    }

    // Default: Block if secret is missing or wrong
    context.Response.StatusCode = 403; 
    await context.Response.WriteAsync("Forbidden");
});

var cache = app.Services.GetRequiredService<IMemoryCache>();

app.UseCors(policy => 
    policy.WithOrigins(
        "https://danstore-ms.vercel.app", 
        "http://localhost:8080", 
        "http://localhost:5173"
    )
    .AllowAnyMethod()
    .AllowAnyHeader()
);

app.UseResponseCompression();
// app.UseDefaultFiles();
// app.UseStaticFiles();
// app.MapFallbackToFile("index.html");

// Helper to extract ID from URL or return ID
string ExtractId(string input)
{
    if (string.IsNullOrWhiteSpace(input)) return "";
    var match =System.Text.RegularExpressions.Regex.Match(input, @"[9][a-zA-Z0-9]{11}");
    return match.Success ? match.Value : input;
}

// Helper to parse ID type from query parameter
IdentiferType ParseIdType(string? typeStr)
{
    if (string.IsNullOrWhiteSpace(typeStr))
        return IdentiferType.ProductID;
        
    return typeStr switch
    {
        "url" => IdentiferType.ProductID, // URLs are parsed to ProductID
        "ProductId" => IdentiferType.ProductID,
        "PackageFamilyName" => IdentiferType.PackageFamilyName,
        "ContentId" => IdentiferType.ContentID,
        "XboxTitleId" => IdentiferType.XboxTitleID,
        "LegacyXboxProductId" => IdentiferType.LegacyXboxProductID,
        "LegacyWindowsStoreProductId" => IdentiferType.LegacyWindowsStoreProductID,
        "LegacyWindowsPhoneProductId" => IdentiferType.LegacyWindowsPhoneProductID,
        _ => IdentiferType.ProductID // Default fallback
    };
}

// Helper to parse Environment from query parameter
DCatEndpoint ParseEnvironment(string? envStr)
{
    if (string.IsNullOrWhiteSpace(envStr))
        return DCatEndpoint.Production;
        
    return envStr switch
    {
        "Production" => DCatEndpoint.Production,
        "Int" => DCatEndpoint.Int,
        "Xbox" => DCatEndpoint.Xbox,
        "XboxInt" => DCatEndpoint.XboxInt,
        "Dev" => DCatEndpoint.Dev,
        "OneP" => DCatEndpoint.OneP,
        "OnePInt" => DCatEndpoint.OnePInt,
        _ => DCatEndpoint.Production // Default fallback
    };
}

// Search API - WITH THUMBNAILS & PFN + FULL PARAM SUPPORT
// Note: 'family' param removed - using 'packageFamily' for device filtering
app.MapGet("/api/search", async (string query, string? environment, string? packageFamily) =>
{
    environment ??= "Production";
    packageFamily ??= "Desktop";
    
    var cacheKey = $"search_{query}_{environment}_{packageFamily}";

    if (cache.TryGetValue(cacheKey, out object? cachedResult))
        return Results.Json(cachedResult);

    // Create handler with proper environment
    var endpoint = ParseEnvironment(environment);
    var handler = new DisplayCatalogHandler(endpoint, new Locale(Market.US, Lang.en, true));
    
    // Use packageFamily for DeviceFamily - this is what actually filters results
    if (!Enum.TryParse<DeviceFamily>(packageFamily, true, out var df)) df = DeviceFamily.Desktop;
    
    // Performance: Run search request with the correct device family
    var results = await handler.SearchDCATAsync(query, df);
    
    // "Power Search" - Enrich top results with full query details for images
    var enrichedResults = new System.Collections.Concurrent.ConcurrentBag<object>();
    var topResults = results.Results.Take(10).ToList(); // Enrich top 10 for speed/performance balance
    var remainingResults = results.Results.Skip(10).Take(40).ToList();

    await Parallel.ForEachAsync(topResults, async (r, ct) => 
    {
        var prod = r.Products?[0];
        if (prod == null) return;
        
        try 
        {
            // Create a dedicated handler for this query - using same environment
            var detailHandler = new DisplayCatalogHandler(endpoint, new Locale(Market.US, Lang.en, true));
            await detailHandler.QueryDCATAsync(prod.ProductId);
            
            if (detailHandler.IsFound)
            {
                var p = detailHandler.ProductListing.Product;
                var l = p.LocalizedProperties?[0];
                var rawImages = l?.Images;
                
                // ENHANCED: Multi-fallback image selection for all environments (Xbox, Production, etc.)
                string? thumbnail = null;
                
                // Try 1: Use ImageHelpers
                thumbnail = ImageHelpers.GetImageUri(ImagePurpose.Poster, detailHandler.ProductListing)?.ToString();
                
                // Try 2: Look for specific image purposes  
                if (string.IsNullOrEmpty(thumbnail) && rawImages != null)
                {
                    thumbnail = rawImages.FirstOrDefault(i => i.ImagePurpose == "Poster")?.Uri
                             ?? rawImages.FirstOrDefault(i => i.ImagePurpose == "Tile")?.Uri
                             ?? rawImages.FirstOrDefault(i => i.ImagePurpose == "BoxArt")?.Uri
                             ?? rawImages.FirstOrDefault(i => i.ImagePurpose == "Logo")?.Uri
                             ?? rawImages.FirstOrDefault(i => i.ImagePurpose == "Hero")?.Uri
                             ?? rawImages.FirstOrDefault(i => i.ImagePurpose == "Screenshot")?.Uri
                             ?? rawImages.FirstOrDefault()?.Uri;
                }
                
                // Try 3: Use original search data images as last fallback
                if (string.IsNullOrEmpty(thumbnail))
                {
                    var searchImages = prod.LocalizedProperties?[0]?.Images;
                    thumbnail = searchImages?.FirstOrDefault(i => i.ImagePurpose == "Poster")?.Uri
                             ?? searchImages?.FirstOrDefault(i => i.ImagePurpose == "Tile")?.Uri
                             ?? searchImages?.FirstOrDefault(i => i.ImagePurpose == "BoxArt")?.Uri
                             ?? searchImages?.FirstOrDefault()?.Uri;
                }
                
                // Try 4: FALLBACK TO PRODUCTION for images if still empty (non-Production environments)
                if (string.IsNullOrEmpty(thumbnail) && endpoint != DCatEndpoint.Production)
                {
                    try
                    {
                        var prodHandler = DisplayCatalogHandler.ProductionConfig();
                        await prodHandler.QueryDCATAsync(p.ProductId);
                        if (prodHandler.IsFound)
                        {
                            var prodImages = prodHandler.ProductListing.Product.LocalizedProperties?[0]?.Images;
                            thumbnail = ImageHelpers.GetImageUri(ImagePurpose.Poster, prodHandler.ProductListing)?.ToString()
                                     ?? prodImages?.FirstOrDefault(i => i.ImagePurpose == "Poster")?.Uri
                                     ?? prodImages?.FirstOrDefault(i => i.ImagePurpose == "Tile")?.Uri
                                     ?? prodImages?.FirstOrDefault(i => i.ImagePurpose == "BoxArt")?.Uri
                                     ?? prodImages?.FirstOrDefault()?.Uri;
                        }
                    }
                    catch { /* Production fallback failed, continue without image */ }
                }

                enrichedResults.Add(new
                {
                    productId = p.ProductId,
                    title = l?.ProductTitle ?? prod.Title,
                    developer = l?.DeveloperName ?? prod.LocalizedProperties?[0]?.DeveloperName,
                    publisher = l?.PublisherName ?? prod.LocalizedProperties?[0]?.PublisherName,
                    thumbnail = thumbnail,
                    productKind = p.ProductKind,
                    description = l?.ShortDescription ?? prod.LocalizedProperties?[0]?.ShortDescription,
                    packageFamilyName = p.Properties?.PackageFamilyName
                });
            }
            else
            {
                 // Fallback to search data if query fails - ENHANCED image fallback
                 var images = prod.LocalizedProperties?[0]?.Images;
                 var thumbnail = images?.FirstOrDefault(i => i.ImagePurpose == "Poster")?.Uri
                              ?? images?.FirstOrDefault(i => i.ImagePurpose == "Tile")?.Uri
                              ?? images?.FirstOrDefault(i => i.ImagePurpose == "BoxArt")?.Uri
                              ?? images?.FirstOrDefault(i => i.ImagePurpose == "Logo")?.Uri
                              ?? images?.FirstOrDefault()?.Uri;
                 enrichedResults.Add(new {
                    productId = prod.ProductId,
                    title = prod.Title,
                    developer = prod.LocalizedProperties?[0]?.DeveloperName,
                    publisher = prod.LocalizedProperties?[0]?.PublisherName,
                    thumbnail = thumbnail,
                    productKind = prod.ProductKind,
                    description = prod.LocalizedProperties?[0]?.ShortDescription,
                    packageFamilyName = prod.Properties?.PackageFamilyName
                 });
            }
        }
        catch 
        {
             // Fallback on error - try to get ANY image
             var images = prod.LocalizedProperties?[0]?.Images;
             enrichedResults.Add(new {
                productId = prod.ProductId ?? "",
                title = prod.Title ?? "",
                thumbnail = images?.FirstOrDefault()?.Uri,
                productKind = prod.ProductKind
             });
        }
    });
    
    // Add remaining results without enrichment - ENHANCED image fallback
    foreach(var r in remainingResults)
    {
        var prod = r.Products?[0];
        var images = prod?.LocalizedProperties?[0]?.Images;
        
        // Multi-fallback for all environments
        var thumbnail = images?.FirstOrDefault(i => i.ImagePurpose == "Poster")?.Uri
                     ?? images?.FirstOrDefault(i => i.ImagePurpose == "Tile")?.Uri
                     ?? images?.FirstOrDefault(i => i.ImagePurpose == "BoxArt")?.Uri
                     ?? images?.FirstOrDefault(i => i.ImagePurpose == "Logo")?.Uri
                     ?? images?.FirstOrDefault(i => i.ImagePurpose == "Hero")?.Uri
                     ?? images?.FirstOrDefault()?.Uri;
                     
        enrichedResults.Add(new {
            productId = prod?.ProductId ?? "",
            title = prod?.Title ?? "",
            developer = prod?.LocalizedProperties?[0]?.DeveloperName,
            publisher = prod?.LocalizedProperties?[0]?.PublisherName,
            thumbnail = thumbnail,
            productKind = prod?.ProductKind,
            description = prod?.LocalizedProperties?[0]?.ShortDescription,
            packageFamilyName = prod?.Properties?.PackageFamilyName
        });
    }

    var response = new
    {
        totalResults = results.TotalResultCount,
        results = enrichedResults.OrderByDescending(x => true).ToList() // Maintain some order (rough)
    };
    
    cache.Set(cacheKey, response, TimeSpan.FromMinutes(60)); // Increased cache duration
    return Results.Json(response);
});

// Query by ID or URL
app.MapGet("/api/query", async (string id, string? type, string? environment) =>
{
    var cleanId = ExtractId(id);
    if (string.IsNullOrWhiteSpace(cleanId))
        return Results.BadRequest(new { error = "Missing or invalid id" });
    
    var idType = ParseIdType(type);
    var endpoint = ParseEnvironment(environment);
    var envName = environment ?? "Production";
    var cacheKey = $"query_{cleanId}_{idType}_{endpoint}";
    if (cache.TryGetValue(cacheKey, out object? cachedResult))
        return Results.Json(cachedResult);

    var handler = new DisplayCatalogHandler(endpoint, new Locale(Market.US, Lang.en, true));
    try 
    {
        await handler.QueryDCATAsync(cleanId, idType);
    }
    catch (Exception ex)
    {
         return Results.BadRequest(new { 
             error = $"Failed to query {envName} environment: {ex.Message}",
             environment = envName,
             productId = cleanId,
             idType = type ?? "ProductId"
         });
    }
    
    if (!handler.IsFound) 
        return Results.Json(new { 
            found = false,
            error = $"Product not found in {envName} environment. Try 'Production' or check the ID.",
            environment = envName,
            productId = cleanId,
            idType = type ?? "ProductId"
        }, statusCode: 404);
    
    var p = handler.ProductListing.Product;
    var l = p.LocalizedProperties?[0];
    var m = p.MarketProperties?[0];
    var usage = m?.UsageData?[0];
    
    // Get ALL images
    var images = l?.Images?.Select(img => new
    {
        purpose = img.ImagePurpose,
        url = img.Uri
    }).ToList();

    // ENHANCED: Robust Image Selection for all environments
    var rawImages = l?.Images;
    
    // Hero image with fallbacks
    var heroUri = ImageHelpers.GetImageUri(ImagePurpose.SuperHeroArt, handler.ProductListing)?.ToString()
        ?? rawImages?.FirstOrDefault(i => i.ImagePurpose == "SuperHeroArt")?.Uri
        ?? rawImages?.FirstOrDefault(i => i.ImagePurpose == "Hero")?.Uri
        ?? rawImages?.FirstOrDefault(i => i.ImagePurpose == "FeaturePromotionalSquareArt")?.Uri
        ?? rawImages?.FirstOrDefault(i => i.ImagePurpose == "Poster")?.Uri;
    
    // Logo image with fallbacks
    var logoUri = ImageHelpers.GetImageUri(ImagePurpose.Logo, handler.ProductListing)?.ToString()
         ?? rawImages?.FirstOrDefault(i => i.ImagePurpose == "Logo")?.Uri
         ?? rawImages?.FirstOrDefault(i => i.ImagePurpose == "Tile")?.Uri
         ?? rawImages?.FirstOrDefault(i => i.ImagePurpose == "BoxArt")?.Uri
         ?? rawImages?.FirstOrDefault(i => i.ImagePurpose == "Icon")?.Uri
         ?? rawImages?.FirstOrDefault()?.Uri;
         
    // Poster image with fallbacks
    var posterUri = ImageHelpers.GetImageUri(ImagePurpose.Poster, handler.ProductListing)?.ToString()
         ?? rawImages?.FirstOrDefault(i => i.ImagePurpose == "Poster")?.Uri
         ?? rawImages?.FirstOrDefault(i => i.ImagePurpose == "BoxArt")?.Uri
         ?? rawImages?.FirstOrDefault(i => i.ImagePurpose == "Tile")?.Uri
         ?? rawImages?.FirstOrDefault()?.Uri;
    
    var response = new
    {
        found = true,
        productId = cleanId,
        packageFamilyName = p.Properties?.PackageFamilyName, // Added PFN
        title = l?.ProductTitle,
        description = l?.ProductDescription,
        shortDescription = l?.ShortDescription,
        developer = l?.DeveloperName,
        publisher = l?.PublisherName,
        releaseDate = m?.OriginalReleaseDate,
        minimumAge = m?.MinimumUserAge,
        productKind = p.ProductKind,
        rating = usage?.AverageRating,
        ratingCount = usage?.RatingCount,
        images = images,
        heroImage = heroUri,
        logoImage = logoUri,
        posterImage = posterUri,
        hasAddons = p.Properties?.HasAddOns ?? false,
        // Extended Details
        lastModified = p.LastModifiedDate,
        productType = p.ProductType,
        isMicrosoftProduct = p.IsMicrosoftProduct,
        validationData = p.ValidationData,
        alternateIds = p.AlternateIds?.Select(a => new { type = a.IdType, value = a.Value }).ToList(),
        wuCategoryId = p.DisplaySkuAvailabilities?.FirstOrDefault()?.Sku?.Properties?.FulfillmentData?.WuCategoryId,

        skuId = p.DisplaySkuAvailabilities?.FirstOrDefault()?.Sku?.SkuId,
        contentId = p.AlternateIds?.FirstOrDefault(a => a.IdType == "ContentId")?.Value
    };
    
    cache.Set(cacheKey, response, TimeSpan.FromHours(2)); // High performance caching
    return Results.Json(response);
});

// Get Packages - DETAILED
app.MapGet("/api/packages", async (string id, string? type, string? environment) =>
{
    var cleanId = ExtractId(id);
    var idType = ParseIdType(type);
    var endpoint = ParseEnvironment(environment);
    var cacheKey = $"packages_{cleanId}_{idType}_{endpoint}";
    if (cache.TryGetValue(cacheKey, out object? cachedResult))
        return Results.Json(cachedResult);

    try
    {
        var handler = new DisplayCatalogHandler(endpoint, new Locale(Market.US, Lang.en, true));
        await handler.QueryDCATAsync(cleanId, idType);
        if (!handler.IsFound)
        {
            return Results.Json(new { 
                error = true, 
                message = $"Product not found in {environment ?? "Production"} environment. Try a different environment or check the ID.",
                environment = environment ?? "Production",
                productId = cleanId
            }, statusCode: 404);
        }
        
        // Null safety checks
        if (handler.ProductListing == null || handler.ProductListing.Product == null)
        {
            return Results.Json(new { 
                error = true, 
                message = $"Product data unavailable in {environment ?? "Production"} environment. This product may not support package downloads.",
                environment = environment ?? "Production",
                productId = cleanId
            }, statusCode: 404);
        }
    
    var pkgs = await handler.GetPackagesForProductAsync();
    
    // Handle null or empty packages
    if (pkgs == null || pkgs.Count == 0)
    {
        return Results.Json(new { 
            error = true, 
            message = $"No downloadable packages found for this product in {environment ?? "Production"}. This product may not support package downloads or may require a different environment.",
            environment = environment ?? "Production",
            productId = cleanId
        }, statusCode: 404);
    }
    
    // EXTRACT TITLE for History/UX with null safety
    var title = handler.ProductListing?.Product?.LocalizedProperties?.FirstOrDefault()?.ProductTitle 
             ?? handler.ProductListing?.Product?.Title
             ?? "Unknown Product";

    var response = new
    {
        productId = cleanId,
        name = title, // ADDED: Product Name
        totalPackages = pkgs.Count,
        packages = pkgs.Select(p => new
        {
            name = !string.IsNullOrEmpty(p.PackageMoniker) && p.PackageMoniker.Contains('_') ? p.PackageMoniker.Split('_')[0] : p.PackageMoniker ?? "Unknown",
            fileName = p.PackageMoniker ?? "",
            type = p.RawPackageType ?? p.PackageType?.ToString() ?? "Unknown",
            architecture =  p.PackageMoniker?.ToLower().Contains("x64") == true ? "x64" :
                           p.PackageMoniker?.ToLower().Contains("x86") == true ? "x86" :
                           p.PackageMoniker?.ToLower().Contains("arm64") == true ? "arm64" :
                           p.PackageMoniker?.ToLower().Contains("arm") == true ? "arm" : "neutral",
            url = p.PackageUri?.ToString() ?? "",
            updateId = p.UpdateId ?? "",
            resourceId = p.ResourceId ?? "",
            version = p.Version?.ToString() ?? "",
            size = p.SizeInBytes,
            digest = p.FileDigest ?? ""
        }).ToList()
    };
    
    cache.Set(cacheKey, response, TimeSpan.FromHours(2));
    return Results.Json(response);
    }
    catch (Exception ex)
    {
        // More descriptive error messages - strip HTML and provide user-friendly text
        var errorMessage = ex.Message;
        
        // Detect common error patterns and provide cleaner messages
        if (ex.Message.Contains("GatewayTimeout") || ex.Message.Contains("504"))
        {
            errorMessage = $"The {environment ?? "Production"} service is temporarily unavailable (timeout). Please try again or use a different environment.";
        }
        else if (ex.Message.Contains("<!DOCTYPE") || ex.Message.Contains("<html"))
        {
            errorMessage = $"The {environment ?? "Production"} service returned an error page. It may be temporarily unavailable.";
        }
        else if (ex.Message.Contains("Object reference"))
        {
            errorMessage = "Product data could not be loaded. This product may not support package downloads.";
        }
        else if (ex.Message.Contains("generation"))
        {
            errorMessage = "This service does not support package generation for this product.";
        }
        else if (ex.Message.Contains("ServiceUnavailable") || ex.Message.Contains("503"))
        {
            errorMessage = $"The {environment ?? "Production"} service is currently unavailable. Please try Production or wait and retry.";
        }
        else if (ex.Message.Contains("NotFound") || ex.Message.Contains("404"))
        {
            errorMessage = "Product not found in this environment. Try Production.";
        }
        
        return Results.Json(new { 
            error = true, 
            message = $"Error fetching packages from {environment ?? "Production"}: {errorMessage}",
            environment = environment ?? "Production",
            productId = cleanId
        }, statusCode: 500);
    }
});

// Get Addons
app.MapGet("/api/addons", async (string id, string? type, string? environment) =>
{
    var cleanId = ExtractId(id);
    var idType = ParseIdType(type);
    var endpoint = ParseEnvironment(environment);
    var cacheKey = $"addons_{cleanId}_{idType}_{endpoint}";
    if (cache.TryGetValue(cacheKey, out object? cachedResult))
        return Results.Json(cachedResult);
    
    try
    {
        var handler = new DisplayCatalogHandler(endpoint, new Locale(Market.US, Lang.en, true));
        await handler.QueryDCATAsync(cleanId, idType);
        if (!handler.IsFound) return Results.NotFound();
        
        var addons = await handler.GetAddonsForProductAsync();
        var response = new
        {
            productId = cleanId,
            totalAddons = addons.Count,
            addons = addons.Select(a => new
            {
                productId = a.ProductID,
                title = a.DisplayName,
                type = a.ProductType.ToString()
            }).ToList()
        };
        
        cache.Set(cacheKey, response, TimeSpan.FromHours(2));
        return Results.Json(response);
    }
    catch
    {
        return Results.Json(new { productId = cleanId, totalAddons = 0, addons = new object[] { } });
    }
});

// Convert ID
app.MapGet("/api/convert", async (string id, string? type) =>
{
    type ??= "ProductID";
    try
    {
        string cleanId = id;
        IdentiferType idType = IdentiferType.ProductID;

        switch (type.ToLower())
        {
            case "url":
            case "productid":
                idType = IdentiferType.ProductID;
                cleanId = ExtractId(id); 
                break;
            case "packagefamilyname":
                idType = IdentiferType.PackageFamilyName;
                cleanId = id.Trim();
                break;
            case "contentid":
                idType = IdentiferType.ContentID;
                cleanId = id.Trim();
                break;
            case "xboxtitleid":
                idType = IdentiferType.XboxTitleID;
                cleanId = id.Trim();
                break;
            case "legacywindowsphoneproductid":
                idType = IdentiferType.LegacyWindowsPhoneProductID;
                cleanId = id.Trim();
                break;
            case "legacywindowsstoreproductid":
                idType = IdentiferType.LegacyWindowsStoreProductID;
                cleanId = id.Trim();
                break;
            case "legacyxboxproductid":
                idType = IdentiferType.LegacyXboxProductID;
                cleanId = id.Trim();
                break;
            default:
                // Fallback attempt
                if (Enum.TryParse<IdentiferType>(type, true, out var parsed))
                {
                    idType = parsed;
                }
                cleanId = id.Trim();
                break;
        }
        
        Console.WriteLine($"[DEBUG] /api/convert - ID: {cleanId}, Type: {type}, IdType: {idType}");
        
        var handler = DisplayCatalogHandler.ProductionConfig();
        await handler.QueryDCATAsync(cleanId, idType);
        
        Console.WriteLine($"[DEBUG] Query complete - IsFound: {handler.IsFound}");
        Console.WriteLine($"[DEBUG] ProductListing: {(handler.ProductListing != null ? "NOT NULL" : "NULL")}");
        Console.WriteLine($"[DEBUG] Product: {(handler.ProductListing?.Product != null ? "NOT NULL" : "NULL")}");
        
        if (!handler.IsFound || handler.ProductListing?.Product == null)
            return Results.NotFound(new { error = "Product not found" });
        
        var product = handler.ProductListing.Product;
        return Results.Json(new
        {
            productId = product.ProductId,
            packageFamilyName = product.Properties?.PackageFamilyName,
            title = product.LocalizedProperties?.FirstOrDefault()?.ProductTitle,
            productKind = product.ProductKind,
            legacyId = product.AlternateIds?.FirstOrDefault(a => a.IdType == "LegacyProductId")?.Value,
            alternateIds = product.AlternateIds?.Select(a => new { type = a.IdType, value = a.Value }).ToList(),
            wuCategoryId = product.DisplaySkuAvailabilities?.FirstOrDefault()?.Sku?.Properties?.FulfillmentData?.WuCategoryId 
        });
    }
    catch (Exception ex)
    {
        return Results.Problem(ex.Message);
    }
});

Console.WriteLine("╔════════════════════════════════════════════════════╗");
Console.WriteLine("║        COMPLETE StoreLib API - ALL FEATURES        ║");
Console.WriteLine("╚════════════════════════════════════════════════════╝");
Console.WriteLine("✅ Search, Query, Packages, Addons, Convert");
Console.WriteLine("⚡ Ultra-fast with caching!\n");

app.Run();
