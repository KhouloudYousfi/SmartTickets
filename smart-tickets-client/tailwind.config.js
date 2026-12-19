/** @type {import('tailwindcss').Config} */
export default {
    content: [
      "./index.html",
      "./src/**/*.{js,ts,jsx,tsx}",
    ],
    darkMode: "class",
    theme: {
        extend: {
            keyframes: {
                "page-enter": {
                    "0%": { opacity: "0", transform: "translate3d(0, 1.1rem, 0) scale(0.985)" },
                    "100%": { opacity: "1", transform: "translate3d(0, 0, 0) scale(1)" }
                }
            },
            animation: {
                "page-enter": "page-enter 750ms cubic-bezier(0.16, 1, 0.3, 1) both"
            },
            "colors": {
                "error": "#ffb4ab",
                "on-error": "#690005",
                "error-container": "#93000a",
                "on-tertiary-fixed-variant": "#7f2b00",
                "on-background": "var(--theme-text)",
                "on-secondary-container": "#fff7f4",
                "tertiary-fixed": "#ffdbce",
                "surface-tint": "#ffb59f",
                "status-warning": "#F59E0B",
                "on-error-container": "#ffdad6",
                "tertiary-container": "#f16522",
                "surface-container-high": "var(--theme-elevated)",
                "on-primary": "#5e1700",
                "surface-card": "var(--theme-card)",
                "surface-border": "var(--theme-border-solid)",
                "on-tertiary-fixed": "#370e00",
                "status-success": "#22C55E",
                "surface-container-low": "var(--theme-surface)",
                "secondary-container": "#ca4500",
                "secondary-fixed-dim": "#ffb59b",
                "secondary": "#ffb59b",
                "primary": "#F05A28",
                "surface": "var(--theme-surface)",
                "inverse-primary": "#ae3100",
                "secondary-fixed": "#ffdbcf",
                "primary-fixed-dim": "#ffb59f",
                "inverse-on-surface": "#313030",
                "tertiary-fixed-dim": "#ffb599",
                "primary-container": "#f75f2d",
                "on-surface": "var(--theme-text)",
                "on-secondary": "#5b1a00",
                "tertiary": "#ffb599",
                "status-info": "#3B82F6",
                "on-tertiary-container": "#4e1800",
                "on-secondary-fixed": "#380d00",
                "surface-bright": "var(--theme-card)",
                "status-danger": "#EF4444",
                "on-primary-container": "#531300",
                "text-secondary": "var(--theme-muted)",
                "primary-fixed": "#ffdbd0",
                "surface-container-highest": "var(--theme-elevated)",
                "on-surface-variant": "#e2bfb5",
                "on-primary-fixed": "#3a0a00",
                "surface-container-lowest": "var(--theme-background)",
                "outline-variant": "#5a4139",
                "surface-variant": "var(--theme-elevated)",
                "outline": "#a98a81",
                "surface-container": "var(--theme-surface)",
                "surface-dim": "var(--theme-background)",
                "on-primary-fixed-variant": "#852400",
                "text-primary": "var(--theme-text)",
                "on-secondary-fixed-variant": "#812900",
                "on-tertiary": "#5a1c00",
                "inverse-surface": "#e5e2e1",
                "background": "var(--theme-background)"
            },
            "borderRadius": {
                "DEFAULT": "0.25rem",
                "lg": "0.5rem",
                "xl": "0.75rem",
                "full": "9999px"
            },
            "spacing": {
                "sidebar-width": "260px",
                "xl": "32px",
                "sm": "8px",
                "2xl": "48px",
                "md": "16px",
                "lg": "24px",
                "xs": "4px"
            },
            "fontFamily": {
                "h3": ["Poppins"],
                "body-md": ["Roboto"],
                "h1": ["Poppins"],
                "body-sm": ["Roboto"],
                "mono": ["Roboto Mono"],
                "kpi-xl": ["Rajdhani"],
                "label-caps": ["Rajdhani"],
                "h2": ["Poppins"]
            },
            "fontSize": {
                "h3": ["18px", { "lineHeight": "1.4", "fontWeight": "500" }],
                "body-md": ["14px", { "lineHeight": "1.6", "fontWeight": "400" }],
                "h1": ["32px", { "lineHeight": "1.2", "fontWeight": "700" }],
                "body-sm": ["12px", { "lineHeight": "1.5", "fontWeight": "400" }],
                "mono": ["13px", { "lineHeight": "1.5", "fontWeight": "400" }],
                "kpi-xl": ["28px", { "lineHeight": "1.1", "fontWeight": "700" }],
                "label-caps": ["12px", { "lineHeight": "1", "letterSpacing": "0.05em", "fontWeight": "600" }],
                "h2": ["24px", { "lineHeight": "1.3", "fontWeight": "600" }]
            }
        }
    },
    plugins: [
        require('@tailwindcss/forms'),
        require('@tailwindcss/container-queries')
    ]
}
