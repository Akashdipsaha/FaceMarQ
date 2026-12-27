import type { ButtonHTMLAttributes, ReactNode, Ref } from 'react'
import { Link } from 'react-router'
import { Icon, type IconName, Spinner } from './Icon.tsx'
import { Tooltip } from './Tooltip.tsx'

type Kind = 'primary' | 'secondary' | 'quiet' | 'tint' | 'danger' | 'danger-quiet' | 'glass'

type ButtonProps = Omit<ButtonHTMLAttributes<HTMLButtonElement>, 'type'> & {
  kind?: Kind
  size?: 'sm' | 'md' | 'lg'
  icon?: IconName
  iconEnd?: IconName
  /** Shows a spinner and blocks clicks while the action runs. */
  busy?: boolean
  /** Renders a link that looks like a button. */
  to?: string
  /** A download or an address outside the app. */
  href?: string
  submit?: boolean
  children: ReactNode
  ref?: Ref<HTMLButtonElement>
}

export function Button({ kind = 'secondary', size = 'md', icon, iconEnd, busy, to, href, submit, children, disabled, ref, className, ...rest }: ButtonProps) {
  const inner = (
    <>
      {busy ? <Spinner size={18} /> : icon && <Icon name={icon} size={size === 'lg' ? 22 : 18} />}
      {children}
      {iconEnd && <Icon name={iconEnd} size={16} />}
    </>
  )
  const cls = `btn${className ? ` ${className}` : ''}`
  if (to && !disabled)
    return (
      <Link to={to} className={cls} data-kind={kind} data-size={size} viewTransition>
        {inner}
      </Link>
    )
  if (href && !disabled)
    return (
      <a href={href} className={cls} data-kind={kind} data-size={size}>
        {inner}
      </a>
    )
  return (
    <button ref={ref} type={submit ? 'submit' : 'button'} className={cls} data-kind={kind} data-size={size} disabled={disabled || busy} aria-busy={busy || undefined} {...rest}>
      {inner}
    </button>
  )
}

type IconButtonProps = Omit<ButtonHTMLAttributes<HTMLButtonElement>, 'type'> & {
  icon: IconName
  /** Says what the button does. Shown on hover and read by screen readers. */
  label: string
  size?: 'sm' | 'md'
  fill?: boolean
  busy?: boolean
  /** Small red dot for "something is waiting here". */
  pip?: boolean
  ref?: Ref<HTMLButtonElement>
}

export function IconButton({ icon, label, size = 'md', fill, busy, pip, disabled, ref, ...rest }: IconButtonProps) {
  return (
    <Tooltip text={label}>
      <button ref={ref} type="button" className="icon-btn" data-size={size} aria-label={label} disabled={disabled || busy} {...rest}>
        {busy ? <Spinner size={18} /> : <Icon name={icon} size={size === 'sm' ? 18 : 21} fill={fill} />}
        {pip && <span className="pip" />}
      </button>
    </Tooltip>
  )
}
