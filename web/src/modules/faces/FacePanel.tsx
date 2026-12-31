import { useState } from 'react'
import type { PersonFaces } from '@/api/faces'
import { call, file, useApi, useSend } from '@/app/api'
import { useSession } from '@/app/session'
import { Button, confirm, Empty, Icon, IconButton, Note, Panel, Pill, Skeleton } from '@/ui'
import { EnrolDialog } from './Enrol'
import { dayOf, plural, Retry } from './parts'
import './faces.css'

const languages: Record<string, string> = { en: 'English', hi: 'Hindi', bn: 'Bengali' }

/** Enrolment and stored faces of one person. Shown on their profile. */
export function FacePanel({ employeeId: id }: { employeeId: number }) {
  const { can } = useSession()
  const manage = can('faces.manage')
  const { data: p, error, refetch } = useApi<PersonFaces>(`faces/people/${id}`, {}, { keep: false })
  const [enrol, setEnrol] = useState(false)
  const areas = ['faces', 'people', 'terminals', 'today']
  const remove = useSend((face: number) => call('DELETE', `faces/people/${id}/${face}`), { areas, done: 'Picture removed.' })
  const withdraw = useSend(() => call('DELETE', `faces/people/${id}/consent`), { areas, done: 'Permission withdrawn. The face is deleted.' })
  if (error && !p) return <Retry error={error} again={() => void refetch()} />
  if (!p) return <Skeleton h={300} r={18} />
  const { consent } = p
  const old = p.faces.length > 0 && !p.faces.some((f) => f.current)

  const takeBack = async () => {
    const body = `The stored face${p.wallTerminals ? ` is deleted, and ${plural(p.wallTerminals, 'terminal')} will remove it too` : ' is deleted'}. ${p.name} then needs another way to punch, such as number and PIN.`
    if (await confirm({ title: `Withdraw the permission of ${p.name}?`, body, action: 'Withdraw and delete', danger: true })) withdraw.mutate()
  }
  return (
    <div className="split">
      <Panel
        title="Stored face"
        sub="Used by FaceMarq kiosks to recognise this person."
        actions={manage && p.active && p.faces.length > 0 && <Button icon="camera" onClick={() => setEnrol(true)}>Take new pictures</Button>}
      >
        {p.faces.length === 0 ? (
          <Empty icon="scan-smiley" title="No face stored yet" action={manage && p.active && <Button kind="primary" icon="camera" onClick={() => setEnrol(true)}>Store a face</Button>}>
            {p.active ? 'It takes about half a minute with a camera. Photos work as well.' : 'Faces are stored only for people who work here.'}
          </Empty>
        ) : (
          <div className="stack">
            {old && <Note tone="late">These pictures were made with an earlier recognition. Take new ones so that kiosks know this person.</Note>}
            <div className="fc-shots">
              {p.faces.map((f, i) => (
                <figure key={f.id}>
                  {f.photoId ? <img src={file(f.photoId)!} alt={`Picture ${i + 1} of ${p.name}`} width={160} height={160} /> : <span className="fc-nopic"><Icon name="user" size={44} /></span>}
                  <figcaption>
                    <span className="fc-two">
                      <b>{dayOf(f.createdAt)}</b>
                      <small>{f.source === 'Camera' ? 'Taken with the camera' : f.source === 'Photo' ? 'From a photo' : f.source}</small>
                      <small>{f.by ? `by ${f.by}` : ' '}</small>
                    </span>
                    {manage && (
                      <IconButton
                        size="sm"
                        icon="trash"
                        label={`Remove picture ${i + 1}`}
                        onClick={async () => {
                          if (await confirm({ title: 'Remove this picture?', body: p.faces.length === 1 ? 'It is the only one. Kiosks will not recognise this person any more.' : 'The other pictures stay.', action: 'Remove picture', danger: true })) remove.mutate(f.id)
                        }}
                      />
                    )}
                  </figcaption>
                </figure>
              ))}
            </div>
          </div>
        )}
      </Panel>
      <div className="stack">
        <Panel title="Permission" actions={consent.given ? <Pill tone="ok" icon="check-circle">Given</Pill> : <Pill tone={consent.withdrawnAt ? 'away' : 'late'} icon={consent.withdrawnAt ? 'hand-palm' : 'question'}>{consent.withdrawnAt ? 'Withdrawn' : 'Not asked yet'}</Pill>}>
          <div className="stack">
            <p className="muted">
              {consent.given
                ? `Given on ${dayOf(consent.givenAt)} in ${languages[consent.language ?? ''] ?? consent.language}, text version ${consent.version}${consent.recordedBy ? `, recorded by ${consent.recordedBy}` : ''}.`
                : consent.withdrawnAt
                  ? `Withdrawn on ${dayOf(consent.withdrawnAt)}. No face may be stored until the person agrees again.`
                  : 'The person is asked before the first picture is taken.'}
            </p>
            {manage && consent.given && (
              <div>
                <Button kind="danger-quiet" icon="hand-palm" busy={withdraw.isPending} onClick={() => void takeBack()}>
                  Withdraw permission
                </Button>
              </div>
            )}
          </div>
        </Panel>
        <Panel title="Wall terminals">
          <p className="muted">{p.wallTerminals && consent.withdrawnAt && !consent.given ? `${plural(p.wallTerminals, 'wall terminal')} still ${p.wallTerminals === 1 ? 'holds' : 'hold'} the face and will remove it at the next contact.` : p.wallTerminals ? `${plural(p.wallTerminals, 'wall terminal')} ${p.wallTerminals === 1 ? 'holds' : 'hold'} a face of this person. Those faces work only there; a kiosk needs its own pictures.` : 'No wall terminal holds a face of this person.'}</p>
        </Panel>
      </div>
      {enrol && <EnrolDialog id={id} onClose={() => setEnrol(false)} />}
    </div>
  )
}
