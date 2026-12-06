/**
 * @date 2026-11-21
 * @purpose Top-level TeamUp React application component.
 */
import { AppProviders } from "@/app/providers";
import { AppRouter } from "@/app/router";
import { ErrorBoundary } from "@/components/ui/ErrorBoundary";

export function App() {
  return (
    <ErrorBoundary variant="root">
      <AppProviders>
        <AppRouter />
      </AppProviders>
    </ErrorBoundary>
  );
}

export default App;
