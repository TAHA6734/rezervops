import { Link, NavLink, Outlet } from 'react-router'

const nav = ({ isActive }: { isActive: boolean }) =>
  `rounded px-2 py-1 text-sm ${isActive ? 'text-white underline underline-offset-4' : 'text-white/80 hover:text-white'}`

export default function Layout() {
  return (
    <div className="flex min-h-screen flex-col">
      <header className="bg-ink">
        <div className="mx-auto flex max-w-[72rem] items-center justify-between px-4 py-3">
          <Link to="/" className="font-serif text-xl text-white">
            RezervOps
          </Link>
          <nav className="flex gap-2" aria-label="Ana gezinme">
            <NavLink to="/" end className={nav}>
              Otel ara
            </NavLink>
            <NavLink to="/rezervasyonlarim" className={nav}>
              Rezervasyonlarım
            </NavLink>
          </nav>
        </div>
      </header>
      <main className="flex-1">
        <Outlet />
      </main>
      <footer className="border-t border-kum py-6 text-center text-xs text-ink/60">
        RezervOps, DevOps öğrenme projesidir; gerçek rezervasyon yapılmaz.
      </footer>
    </div>
  )
}
