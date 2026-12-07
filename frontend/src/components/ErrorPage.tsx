import { Link } from 'react-router'

export function ErrorPage() {
  return <Message title="Bir şeyler ters gitti" />
}

export function NotFound() {
  return <Message title="Sayfa bulunamadı" />
}

function Message({ title }: { title: string }) {
  return (
    <div className="mx-auto max-w-[72rem] px-4 py-16">
      <h1 className="text-3xl">{title}</h1>
      <Link to="/" className="mt-4 inline-block text-cini underline">
        Ana sayfaya dön
      </Link>
    </div>
  )
}
