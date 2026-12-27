import type { GetStaticPaths, GetStaticProps } from 'next';
import { Site, type Section } from '../ui/site';

const pages = ['voyage', 'gallery', 'progress'] as const;

export const getStaticPaths: GetStaticPaths = ({ locales }) => ({
  paths: (locales ?? ['zh-CN']).flatMap(locale => pages.map(section => ({ params: { section }, locale }))),
  fallback: false,
});

export const getStaticProps: GetStaticProps = ({ params }) => ({ props: { section: params?.section } });

export default function Page({ section }: { section: Section }) {
  return <Site key={section} section={section} />;
}
