import type { ReactNode } from 'react'

export default function ErrorBanner({ children }: { children: ReactNode }) {
  return (
    <div role="alert" className="rounded-md border border-nar/40 bg-nar/5 px-4 py-3 text-sm text-nar">
      {children}
    </div>
  )
}
