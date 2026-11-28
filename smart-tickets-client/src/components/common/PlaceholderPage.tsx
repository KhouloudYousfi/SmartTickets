interface PlaceholderPageProps {
    title: string;
    subtitle: string;
}

export default function PlaceholderPage({ title, subtitle }: PlaceholderPageProps) {
    return (
        <>
            <div className="flex flex-col gap-xs border-l-[4px] border-primary pl-lg py-sm">
                <h1 id="page-title" className="font-h1 text-white uppercase tracking-tighter">
                    {title}
                </h1>
                <p id="page-subtitle" className="font-body-md text-text-secondary max-w-2xl">
                    {subtitle}
                </p>
            </div>
            <div id="dashboard-content" className="grid grid-cols-12 gap-lg" />
        </>
    );
}
