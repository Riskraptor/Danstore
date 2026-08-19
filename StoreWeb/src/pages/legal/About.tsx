import PageLayout from '@/components/PageLayout';
import Prose from '@/components/Prose';
import { SEO, breadcrumbLd } from '@/components/SEO';
import { SITE } from '@/lib/site';

const About = () => (
  <PageLayout breadcrumbs={[{ name: 'About', path: '/about' }]}>
    <SEO
      title="About DanStore"
      description="DanStore is an independent Windows application discovery and package-information platform. Learn what it does, how it works, and how it relates to Microsoft."
      path="/about"
      jsonLd={breadcrumbLd([{ name: 'Home', path: '/' }, { name: 'About', path: '/about' }])}
    />
    <Prose>
      <h1>About {SITE.name}</h1>
      <p>
        {SITE.name} is an independent web tool for exploring Windows applications and their package
        metadata. It helps developers, IT administrators, and curious users search for apps, inspect
        package details (such as package family names, architectures, and versions), resolve and
        convert Microsoft Store identifiers, and find links to official sources.
      </p>

      <h2>What DanStore does</h2>
      <ul>
        <li><strong>App search</strong> — look up Windows apps by name.</li>
        <li><strong>Package lookup</strong> — view package information for a product.</li>
        <li><strong>Product query</strong> — retrieve details for a specific Product ID.</li>
        <li><strong>ID converter</strong> — translate between Microsoft Store identifier formats.</li>
      </ul>

      <h2>How it works</h2>
      <p>
        {SITE.name} does not maintain its own catalogue of applications. When you make a request, it
        queries Microsoft's public catalogue services in real time and presents the returned
        metadata in a readable form. Package and download links point to Microsoft's own content
        delivery network — {SITE.name} does not host, repackage, or redistribute application files.
      </p>

      <h2>Independence</h2>
      <p>{SITE.independence}</p>

      <h2>Contact</h2>
      <p>
        Questions, corrections, or removal requests are welcome via the{' '}
        <a href="/contact">contact page</a>.
      </p>
    </Prose>
  </PageLayout>
);

export default About;
