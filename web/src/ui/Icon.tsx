import type { SVGProps } from 'react'
import { ICONS, type IconName } from './icons.gen.ts'

export type { IconName }

type Props = Omit<SVGProps<SVGSVGElement>, 'name' | 'fill'> & {
  name: IconName
  size?: number
  /** Filled weight: use for the selected item or for a status mark. */
  fill?: boolean
  /** Give a label only when the icon stands alone and carries meaning. */
  label?: string
}

export function Icon({ name, size = 20, fill = false, label, className, ...rest }: Props) {
  return (
    <svg
      viewBox="0 0 256 256"
      width={size}
      height={size}
      className={`ico${className ? ` ${className}` : ''}`}
      role={label ? 'img' : undefined}
      aria-label={label}
      aria-hidden={label ? undefined : true}
      {...rest}
    >
      <path d={ICONS[name][fill ? 1 : 0]} />
    </svg>
  )
}

export function Spinner({ size = 18 }: { size?: number }) {
  return <Icon name="spinner-gap" size={size} className="spin" />
}
