import { Link } from 'react-router-dom';
import PageLayout from '@/components/PageLayout';
import Prose from '@/components/Prose';
import { SEO, breadcrumbLd } from '@/components/SEO';
import { SITE } from '@/lib/site';

const About = () => (
  <PageLayout breadcrumbs={[{ name: 'About', path: '/about' }]}>
    <SEO
      title="About DanStore"
      description="What DanStore does, where its data comes from, and how it relates to Microsoft."
      path="/about"
      jsonLd={breadcrumbLd([{ name: 'Home', path: '/' }, { name: 'About', path: '/about' }])}
    />
    <Prose>
      <h1>About {SITE.name}</h1>
      <p>
        {SITE.name} is a free website for the parts of the Microsoft Store that the Store app keeps out of sight: the
        package files behind each app, the identifiers Microsoft uses for it, and details such as declared permissions
        and system requirements. It is built and run by {SITE.author}.
      </p>

      <h2>What you can do with it</h2>
      <ul>
        <li>
          <strong>Search the Store.</strong> Search in your own region and language, or paste a Store link to go
          straight to an app.
        </li>
        <li>
          <strong>Get the package files.</strong> See every MSIX, APPX and dependency Microsoft publishes for an app,
          with checksums, and download them from Microsoft’s servers. {SITE.name} picks the files your PC needs and can
          write a PowerShell script that downloads and installs them.
        </li>
        <li>
          <strong>Read an app’s details.</strong> See its publisher, requirements, permissions, screenshots and the
          winget command.
        </li>
        <li>
          <strong>Convert identifiers.</strong> Translate between Product IDs, package family names, Windows Update
          category IDs and the older Windows 8, Windows Phone and Xbox IDs.
        </li>
      </ul>

      <h2>Where the data comes from</h2>
      <p>
        {SITE.name} has no catalogue of its own. Each lookup asks Microsoft’s public Store and Windows Update services
        at the moment you make it and shows what they return. Download links point to Microsoft’s servers: {SITE.name}{' '}
        does not host, change or redistribute app files, and the published checksums let you confirm a file is the one
        Microsoft released.
      </p>

      <h2>When it helps</h2>
      <p>
        When you need to install an app on a PC where the Store app is blocked, broken or missing (see{' '}
        <Link to="/guides/install-store-apps-without-store">installing Store apps without the Store</Link>), prepare an
        offline install for several machines, or find the identifiers a script or policy needs.
      </p>

      <h2>Independence</h2>
      <p>{SITE.independence}</p>

      <h2>Contact</h2>
      <p>
        Questions, corrections and removal requests are welcome on the <Link to="/contact">contact page</Link>.
      </p>
    </Prose>
  </PageLayout>
);

export default About;
