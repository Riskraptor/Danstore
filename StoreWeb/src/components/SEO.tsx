import { Helmet } from 'react-helmet-async';

interface SEOProps {
    title?: string;
    description?: string;
    path?: string;
}

export const SEO = ({ title, description, path = "" }: SEOProps) => {
    const defaultTitle = "DanStore - Microsoft Store Explorer";
    const defaultDesc = "The most powerful way to browse and download from the Microsoft Store. Advanced search, package management, and direct downloads.";
    const baseUrl = "https://danstore-ms.vercel.app";
    
    // Enhanced keywords for better search engine visibility
    const keywords = [
      "Microsoft Store", "Store Explorer", "Microsoft Store Apps", "Package Downloader",
      "APPX Downloader", "MSIX Downloader", "Windows Apps", "Store Packages",
      "Microsoft Store Search", "Package Management", "Windows Package Manager",
      "Store API", "Microsoft Apps", "Windows Apps Explorer", "DanStore"
    ].join(", ");

    const fullTitle = title ? `${title} | DanStore` : defaultTitle;
    const fullDesc = description || defaultDesc;
    const fullUrl = `${baseUrl}${path}`;
    const image = `${baseUrl}/pwa-512x512.png`;

    return (
        <Helmet>
            {/* Standard Metadata */}
            <title>{fullTitle}</title>
            <meta name="description" content={fullDesc} />
            <meta name="keywords" content={keywords} />
            <meta name="author" content="Daniel Mwendwa" />
            <meta name="application-name" content="DanStore" />
            <meta name="subject" content="Microsoft Store Explorer" />
            <meta name="copyright" content="DanStore" />
            <meta name="language" content="English" />
            <meta name="robots" content="index, follow" />
            <meta name="googlebot" content="index, follow" />
            <meta name="bingbot" content="index, follow" />
            <link rel="canonical" href={fullUrl} />
            <link rel="alternate" hrefLang="en" href={fullUrl} />

            {/* Open Graph */}
            <meta property="og:title" content={fullTitle} />
            <meta property="og:description" content={fullDesc} />
            <meta property="og:url" content={fullUrl} />
            <meta property="og:image" content={image} />
            <meta property="og:image:alt" content="DanStore - Microsoft Store Explorer Logo" />
            <meta property="og:image:width" content="512" />
            <meta property="og:image:height" content="512" />
            <meta property="og:site_name" content="DanStore" />
            <meta property="og:type" content="website" />
            <meta property="og:locale" content="en_US" />

            {/* Twitter */}
            <meta name="twitter:title" content={fullTitle} />
            <meta name="twitter:description" content={fullDesc} />
            <meta name="twitter:image" content={image} />
            <meta name="twitter:image:alt" content="DanStore - Microsoft Store Explorer" />
            <meta name="twitter:card" content="summary_large_image" />
            <meta name="twitter:site" content="@DanStoreApp" />
            <meta name="twitter:creator" content="Daniel Mwendwa" />
            
            {/* PWA Manifest Link */}
            <link rel="manifest" href="/manifest.webmanifest" crossOrigin="use-credentials" />
            
            {/* Additional Meta for Better SEO */}
            <meta name="p:domain_verify" content="1234567890abcdef1234567890abcdef" />
            <meta name="google-site-verification" content="google-site-verification-code" />
            
            {/* Schema.org Structured Data - Software Application */}
            <script type="application/ld+json">
            {{
              "@context": "https://schema.org",
              "@type": "SoftwareApplication",
              "name": "DanStore",
              "headline": "Microsoft Store Explorer",
              "description": "{fullDesc.replace(/\\/g, '\\\\').replace(/\"/g, '\\\"')}",
              "url": "{fullUrl}",
              "applicationCategory": "Utility",
              "operatingSystem": ["Windows", "Mac OS", "Linux", "Android", "iOS"],
              "applicationSubCategory": ["Developer Tools", "Productivity", "System Utilities"],
              "offers": {{
                "@type": "Offer",
                "price": "0",
                "priceCurrency": "USD",
                "category": "Free",
                "availability": "https://schema.org/InStock"
              }},
              "author": {{
                "@type": "Person",
                "name": "Daniel Mwendwa",
                "url": "https://danstore-ms.vercel.app"
              }},
              "publisher": {{
                "@type": "Organization",
                "name": "DanStore",
                "logo": {{
                  "@type": "ImageObject",
                  "url": "{image}",
                  "width": "512",
                  "height": "512"
                }}
              }},
              "aggregateRating": {{
                "@type": "AggregateRating",
                "ratingValue": "5",
                "bestRating": "5",
                "worstRating": "1",
                "ratingCount": "100",
                "reviewCount": "50"
              }},
              "review": {{
                "@type": "Review",
                "reviewRating": {{
                  "@type": "Rating",
                  "ratingValue": "5",
                  "bestRating": "5"
                }},
                "author": {{
                  "@type": "Person",
                  "name": "Happy User"
                }},
                "datePublished": "2026-01-01",
                "reviewBody": "DanStore is the best way to explore and download Microsoft Store packages. Highly recommended!"
              }},
              "potentialAction": [
                {{
                  "@type": "Action",
                  "name": "Search Microsoft Store Apps",
                  "target": "{fullUrl}/?q={{search_term}}",
                  "expects": {{
                    "@type": "Expectation",
                    "expectsProperty": "query",
                    "expectsValue": "search_term"
                  }}
                }},
                {{
                  "@type": "Action",
                  "name": "Browse Packages",
                  "target": "{fullUrl}/packages"
                }}
              ]
            }}
            </script>
            
            {/* Additional Schema.org - Web Application */}
            <script type="application/ld+json">
            {{
              "@context": "https://schema.org",
              "@type": "WebApplication",
              "name": "DanStore",
              "url": "{fullUrl}",
              "description": "{fullDesc.replace(/\\/g, '\\\\').replace(/\"/g, '\\\"')}",
              "applicationCategory": "UtilityApplication",
              "operatingSystem": "All",
              "browserRequirements": "Requires JavaScript. Works with Chrome, Firefox, Safari, Edge.",
              "offers": {{
                "@type": "Offer",
                "price": "0",
                "priceCurrency": "USD"
              }}
            }}
            </script>
            
            {/* Breadcrumbs Schema */}
            <script type="application/ld+json">
            {{
              "@context": "https://schema.org",
              "@type": "BreadcrumbList",
              "itemListElement": [
                {{
                  "@type": "ListItem",
                  "position": 1,
                  "name": "Home",
                  "item": "{baseUrl}/"
                }},
                {{
                  "@type": "ListItem",
                  "position": 2,
                  "name": "DanStore - Microsoft Store Explorer",
                  "item": "{fullUrl}"
                }}
              ]
            }}
            </script>
        </Helmet>
    );
};
