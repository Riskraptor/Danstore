using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using StoreLib.Services;
using StoreLib.Models;
using StoreLib.Utilities;
using System.Linq;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHealthChecks();
// Rate Limiting
builder.Services.AddRateLimiter(options =>
{
    options.GlobalLimiter = System.Threading.RateLimiting.PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        return System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
            factory: partition => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                AutoReplenishment = true,
                PermitLimit = 100,
                QueueLimit = 2,
                Window = TimeSpan.FromMinutes(1)
            });
    });
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
});

var app = builder.Build();

var cache = app.Services.GetRequiredService<IMemoryCache>();

// Pipeline Configuration
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    // Enable Swagger even in production for easy testing (optional, usually dev only)
    app.UseSwagger();
    app.UseSwaggerUI(); 
}

app.UseCors(policy => policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader());
app.UseResponseCompression();
app.UseRateLimiter(); // Enable Rate Limiting
app.MapHealthChecks("/health"); // Enable Health Check endpoint
app.UseStaticFiles();
app.MapFallbackToFile("index.html");

// Helper to extract ID from URL or return ID
string ExtractId(string input)
{
    if (string.IsNullOrWhiteSpace(input)) return "";
    var match = System.Text.RegularExpressions.Regex.Match(input, @"[9][a-zA-Z0-9]{11}");
    return match.Success ? match.Value : input;
}

// Search API - WITH THUMBNAILS & PFN
app.MapGet("/api/search", async (string query, string family = "Desktop") =>
{
    var cacheKey = $"search_{query}_{family}";
    if (cache.TryGetValue(cacheKey, out object? cachedResult))
        return Results.Json(cachedResult);

    var handler = DisplayCatalogHandler.ProductionConfig();
    if (!Enum.TryParse<DeviceFamily>(family, true, out var df)) df = DeviceFamily.Desktop;
    
    // Performance: Run search request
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
            // Create a dedicated handler for this query
            var detailHandler = DisplayCatalogHandler.ProductionConfig();
            await detailHandler.QueryDCATAsync(prod.ProductId);
            
            if (detailHandler.IsFound)
            {
                var p = detailHandler.ProductListing.Product;
                var l = p.LocalizedProperties?[0];
                var rawImages = l?.Images;
                
                // Superior Image Selection from Query Data
                var thumbnail = ImageHelpers.GetImageUri(ImagePurpose.Poster, detailHandler.ProductListing)?.ToString()
                    ?? rawImages?.FirstOrDefault(i => i.ImagePurpose == "Poster" || i.ImagePurpose == "BoxArt")?.Uri 
                    ?? rawImages?.FirstOrDefault()?.Uri;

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
                 // Fallback to search data if query fails
                 var images = prod.LocalizedProperties?[0]?.Images;
                 enrichedResults.Add(new {
                    productId = prod.ProductId,
                    title = prod.Title,
                    developer = prod.LocalizedProperties?[0]?.DeveloperName,
                    publisher = prod.LocalizedProperties?[0]?.PublisherName,
                    thumbnail = images?.FirstOrDefault(i => i.ImagePurpose == "Poster" || i.ImagePurpose == "BoxArt")?.Uri ?? images?.FirstOrDefault()?.Uri,
                    productKind = prod.ProductKind,
                    description = prod.LocalizedProperties?[0]?.ShortDescription,
                    packageFamilyName = prod.Properties?.PackageFamilyName
                 });
            }
        }
        catch 
        {
             // Fallback on error
             enrichedResults.Add(new {
                productId = prod.ProductId ?? "",
                title = prod.Title ?? "",
                thumbnail = prod.LocalizedProperties?[0]?.Images?.FirstOrDefault()?.Uri,
                productKind = prod.ProductKind
             });
        }
    });
    
    // Add remaining results without enrichment
    foreach(var r in remainingResults)
    {
        var prod = r.Products?[0];
        var images = prod?.LocalizedProperties?[0]?.Images;
        enrichedResults.Add(new {
            productId = prod?.ProductId ?? "",
            title = prod?.Title ?? "",
            developer = prod?.LocalizedProperties?[0]?.DeveloperName,
            publisher = prod?.LocalizedProperties?[0]?.PublisherName,
            thumbnail = images?.FirstOrDefault(i => i.ImagePurpose == "Poster" || i.ImagePurpose == "BoxArt")?.Uri ?? images?.FirstOrDefault()?.Uri,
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
app.MapGet("/api/query", async (string id) =>
{
    var cleanId = ExtractId(id);
    var cacheKey = $"query_{cleanId}";
    if (cache.TryGetValue(cacheKey, out object? cachedResult))
        return Results.Json(cachedResult);

    var handler = DisplayCatalogHandler.ProductionConfig();
    try 
    {
        await handler.QueryDCATAsync(cleanId);
    }
    catch (Exception ex)
    {
         return Results.BadRequest(new { error = ex.Message });
    }
    
    if (!handler.IsFound) 
        return Results.NotFound(new { error = "Product not found" });
    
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

    // Robust Image Selection
    var rawImages = l?.Images;
    var heroUri = ImageHelpers.GetImageUri(ImagePurpose.SuperHeroArt, handler.ProductListing)?.ToString()
        ?? rawImages?.FirstOrDefault(i => i.ImagePurpose == "SuperHeroArt" || i.ImagePurpose == "Hero")?.Uri;
    
    var logoUri = ImageHelpers.GetImageUri(ImagePurpose.Logo, handler.ProductListing)?.ToString()
         ?? rawImages?.FirstOrDefault(i => i.ImagePurpose == "Logo" || i.ImagePurpose == "BoxArt" || i.ImagePurpose == "Tile" || i.ImagePurpose == "Icon")?.Uri;
         
    var posterUri = ImageHelpers.GetImageUri(ImagePurpose.Poster, handler.ProductListing)?.ToString()
         ?? rawImages?.FirstOrDefault(i => i.ImagePurpose == "Poster")?.Uri;
    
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
app.MapGet("/api/packages", async (string id) =>
{
    var cleanId = ExtractId(id);
    var cacheKey = $"packages_{cleanId}";
    if (cache.TryGetValue(cacheKey, out object? cachedResult))
        return Results.Json(cachedResult);

    var handler = DisplayCatalogHandler.ProductionConfig();
    await handler.QueryDCATAsync(cleanId);
    if (!handler.IsFound) return Results.NotFound();
    
    var pkgs = await handler.GetPackagesForProductAsync();
    var response = new
    {
        productId = cleanId,
        totalPackages = pkgs.Count,
        packages = pkgs.Select(p => new
        {
            name = !string.IsNullOrEmpty(p.PackageMoniker) && p.PackageMoniker.Contains('_') ? p.PackageMoniker.Split('_')[0] : p.PackageMoniker ?? "Unknown",
            fileName = p.PackageMoniker,
            type = p.RawPackageType ?? p.PackageType.ToString(),
            architecture =  p.PackageMoniker?.ToLower().Contains("x64") == true ? "x64" :
                           p.PackageMoniker?.ToLower().Contains("x86") == true ? "x86" :
                           p.PackageMoniker?.ToLower().Contains("arm64") == true ? "arm64" :
                           p.PackageMoniker?.ToLower().Contains("arm") == true ? "arm" : "neutral",
            url = p.PackageUri?.ToString(),
            updateId = p.UpdateId,
            resourceId = p.ResourceId,
            version = p.Version?.ToString(),
            size = p.SizeInBytes,
            digest = p.FileDigest
        }).ToList()
    };
    
    cache.Set(cacheKey, response, TimeSpan.FromHours(2));
    return Results.Json(response);
});

// Get Addons
app.MapGet("/api/addons", async (string id) =>
{
    var cleanId = ExtractId(id);
    var cacheKey = $"addons_{cleanId}";
    if (cache.TryGetValue(cacheKey, out object? cachedResult))
        return Results.Json(cachedResult);
    
    try
    {
        var handler = DisplayCatalogHandler.ProductionConfig();
        await handler.QueryDCATAsync(cleanId);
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
app.MapGet("/api/convert", async (string id, string type = "ProductID") =>
{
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
        
        var handler = DisplayCatalogHandler.ProductionConfig();
        await handler.QueryDCATAsync(cleanId, idType);
        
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
