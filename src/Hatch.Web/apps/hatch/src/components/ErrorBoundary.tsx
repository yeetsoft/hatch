import { Component } from 'react';
import type { ErrorInfo, ReactNode } from 'react';
import { clientLogger } from '../lib/clientLogger';

interface ErrorBoundaryProps {
  children: ReactNode;
  /** A change of this value clears a caught error, so the next page a person
      opens is tried afresh rather than left showing the last one's failure. */
  resetKey?: string;
  /** What to draw in place of the children after a throw. Without one the
      message of the error is drawn, which is what the whole app wants. */
  fallback?: ReactNode;
}

interface ErrorBoundaryState {
  error: Error | null;
}

// A render-time throw would otherwise unmount the whole tree and leave a
// blank screen with no indication of what happened - this is the one place
// React still requires a class component (no hook equivalent exists yet).
export class ErrorBoundary extends Component<ErrorBoundaryProps, ErrorBoundaryState> {
  state: ErrorBoundaryState = { error: null };

  static getDerivedStateFromError(error: Error): ErrorBoundaryState {
    return { error };
  }

  componentDidCatch(error: Error, info: ErrorInfo) {
    clientLogger.error('React render error', {
      message: error.message,
      stack: error.stack,
      componentStack: info.componentStack,
    });
  }

  componentDidUpdate(previous: ErrorBoundaryProps) {
    if (this.state.error && previous.resetKey !== this.props.resetKey) this.setState({ error: null });
  }

  render() {
    if (this.state.error) {
      if (this.props.fallback !== undefined) return this.props.fallback;
      return (
        <div className="hatch-crash-note" role="alert">
          Hatch crashed — {this.state.error.message}
        </div>
      );
    }
    return this.props.children;
  }
}
