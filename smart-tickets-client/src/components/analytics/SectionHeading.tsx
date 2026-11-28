type SectionHeadingProps = {
  id: string;
  title: string;
  level?: 'h2' | 'h3';
  className?: string;
};

export default function SectionHeading({
  id,
  title,
  level = 'h2',
  className = '',
}: SectionHeadingProps) {
  const Heading = level;

  return (
    <Heading id={id} className={`${className} text-xs font-semibold uppercase tracking-[.25em] text-primary`}>
      {title}
    </Heading>
  );
}
