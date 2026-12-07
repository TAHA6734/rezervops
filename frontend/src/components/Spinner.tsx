export default function Spinner({ text = 'Yükleniyor…' }: { text?: string }) {
  return (
    <p role="status" className="py-8 text-sm text-ink/70">
      {text}
    </p>
  )
}
