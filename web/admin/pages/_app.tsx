import type { AppProps } from 'next/app';
import Head from 'next/head';
import '../styles/operations.css';

export default function App({ Component, pageProps }: AppProps) {
  return (
    <>
      <Head>
        <meta name="robots" content="noindex,nofollow" />
      </Head>
      <Component {...pageProps} />
    </>
  );
}
