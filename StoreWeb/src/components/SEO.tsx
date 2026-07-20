import { Helmet } from 'react-helmet-async';

interface SEOProps {
    title?: string;
    description?: string;
    path?: string;
}

export const SEO = ({ title, description, path = "" }: SEOProps) => {
    const defaultTitle = "DanStore | The Ultimate Store Explorer";
    const defaultDesc = "Explore the Microsoft Store like never before. Advanced search, manifest details, and package downloads. Crafted by Daniel Mwendwa.";
    const baseUrl = "https://danstore-ms.vercel.app";

    const fullTitle = title ? `${title} | DanStore` : defaultTitle;
    const fullDesc = description || defaultDesc;
    const fullUrl = `${baseUrl}${path}`;
    const image = `${baseUrl}/pwa-512x512.png`;

    return (
        <Helmet>
            {/* Standard Metadata */}
            <title>{fullTitle}</title>
            <meta name="description" content={fullDesc} />
            <link rel="canonical" href={fullUrl} />

            {/* Open Graph */}
            <meta property="og:title" content={fullTitle} />
            <meta property="og:description" content={fullDesc} />
            <meta property="og:url" content={fullUrl} />
            <meta property="og:image" content={image} />

            {/* Twitter */}
            <meta name="twitter:title" content={fullTitle} />
            <meta name="twitter:description" content={fullDesc} />
            <meta name="twitter:image" content={image} />
            
            {/* Schema.org Structured Data - Software Application */}
            <script type="application/ld+json">
            {{
              "@context": "https://schema.org",
              "@type": "SoftwareApplication",
              "name": "DanStore",
              "description": "{fullDesc.replace(/\"/g, '\\\"')}",
              "url": "{fullUrl}",
              "applicationCategory": "Utility",
              "operatingSystem": "Web",
              "offers": {{
                "@type": "Offer",
                "price": "0",
                "priceCurrency": "USD"
              }},
              "author": {{
                "@type": "Person",
                "name": "Daniel Mwendwa"
              }},
              "aggregateRating": {{
                "@type": "AggregateRating",
                "ratingValue": "5",
                "reviewCount": "1"
              }}
            }}
            </script>
        </Helmet>
    );
};
