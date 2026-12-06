import React from 'react';
import ReactDOM from 'react-dom/client';
import App from './App';
import './index.css';

interface ErrorBoundaryState {
  error: Error | null;
}

class AppErrorBoundary extends React.Component<{ children: React.ReactNode }, ErrorBoundaryState> {
  state: ErrorBoundaryState = { error: null };

  static getDerivedStateFromError(error: Error): ErrorBoundaryState {
    return { error };
  }

  render() {
    if (this.state.error) {
      return (
        <div className="h-screen w-screen bg-[#0b0f17] text-slate-200 flex items-center justify-center p-6">
          <div className="max-w-lg w-full rounded-lg border border-red-500/40 bg-slate-900/90 p-5 space-y-3">
            <div className="text-sm font-semibold text-red-400">
              Erro ao iniciar a interface do BladeFlow CNC
            </div>
            <pre className="text-xs text-slate-300 whitespace-pre-wrap break-words bg-black/40 p-3 rounded border border-slate-800">
              {this.state.error.message}
            </pre>
            <button
              type="button"
              onClick={() => window.location.reload()}
              className="px-3 py-1.5 text-xs font-medium rounded bg-sky-600 hover:bg-sky-500 text-white"
            >
              Recarregar Interface
            </button>
          </div>
        </div>
      );
    }
    return this.props.children;
  }
}

ReactDOM.createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <AppErrorBoundary>
      <App />
    </AppErrorBoundary>
  </React.StrictMode>
);
