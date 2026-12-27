import type { AppProps } from 'next/app';
import '../styles/site.css';

export default function LandingApp({ Component, pageProps }: AppProps) {
  return <Component {...pageProps} />;
}
