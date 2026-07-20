import { Component, ErrorInfo, ReactNode } from 'react';

interface Props {
    children: ReactNode;
    fallback?: ReactNode;
}

interface State {
    hasError: boolean;
    error: Error | null;
}

/**
 * Top-level error boundary so that a render error in one component
 * doesn't blank out the entire SPA. Renders a minimal recovery UI
 * and reports the error via the global error tracker.
 */
export class ErrorBoundary extends Component<Props, State> {
    state: State = { hasError: false, error: null };

    static getDerivedStateFromError(error: Error): State {
        return { hasError: true, error };
    }

    componentDidCatch(error: Error, info: ErrorInfo) {
        console.error('[DanStore ErrorBoundary]', error, info.componentStack);
    }

    private handleReload = () => {
        window.location.reload();
    };

    private handleReset = () => {
        this.setState({ hasError: false, error: null });
    };

    render() {
        if (!this.state.hasError) return this.props.children;
        if (this.props.fallback) return this.props.fallback;

        return (
            <div className="min-h-screen flex items-center justify-center bg-background p-6">
                <div className="max-w-md w-full rounded-xl border border-border bg-card p-6 shadow-lg space-y-4">
                    <h2 className="text-xl font-semibold">Something went wrong</h2>
                    <p className="text-sm text-muted-foreground">
                        An unexpected error occurred. You can try again or reload the page.
                    </p>
                    {this.state.error?.message && (
                        <pre className="text-xs bg-muted/40 rounded p-2 overflow-auto max-h-32">
                            {this.state.error.message}
                        </pre>
                    )}
                    <div className="flex gap-2">
                        <button
                            onClick={this.handleReset}
                            className="flex-1 h-9 px-4 rounded-lg bg-primary text-primary-foreground text-sm font-medium hover:bg-primary/90 transition-colors"
                        >
                            Try again
                        </button>
                        <button
                            onClick={this.handleReload}
                            className="flex-1 h-9 px-4 rounded-lg border border-border text-sm font-medium hover:bg-muted/50 transition-colors"
                        >
                            Reload
                        </button>
                    </div>
                </div>
            </div>
        );
    }
}

export default ErrorBoundary;
