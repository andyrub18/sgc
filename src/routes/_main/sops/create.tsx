import { createFileRoute } from '@tanstack/react-router'

export const Route = createFileRoute('/_main/sops/create')({
  component: RouteComponent,
})

function RouteComponent() {
  return <div>Hello "/_main/sops/create"!</div>
}
