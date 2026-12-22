import type { ReactNode } from 'react'

function Icon({ name, children }: { name: string; children: ReactNode }) {
  return (
    <svg
      className={`icon icon-${name}`}
      data-icon={name}
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
      focusable="false"
    >
      {children}
    </svg>
  )
}

/** The product mark: a shopping bag with a spark. */
export const LogoIcon = () => (
  <svg className="logo" viewBox="0 0 32 32" aria-hidden="true" focusable="false">
    <rect width="32" height="32" rx="9" fill="var(--accent)" />
    <path
      d="M9 12h14l-1.2 11.2a2 2 0 0 1-2 1.8h-7.600a2 2 0 0 1-2-1.8zM12.5 12v-1.500a3.500 3.500 0 0 1 7 0V12"
      fill="none"
      stroke="var(--accent-contrast)"
      strokeWidth="1.800"
      strokeLinecap="round"
      strokeLinejoin="round"
    />
    <path d="M16 14.500l1.100 2.900 2.900 1.100-2.900 1.100L16 22.500l-1.100-2.900-2.900-1.100 2.900-1.100z" fill="var(--accent-contrast)" />
  </svg>
)

export const SendIcon = () => (
  <Icon name="send">
    <path d="M12 19V5M5 12l7-7 7 7" />
  </Icon>
)

export const StopIcon = () => (
  <Icon name="stop">
    <rect x="7" y="7" width="10" height="10" rx="2" fill="currentColor" />
  </Icon>
)

export const CheckIcon = () => (
  <Icon name="check">
    <path d="M20 6 9 17l-5-5" />
  </Icon>
)

export const ShieldIcon = () => (
  <Icon name="shield">
    <path d="M12 3 4.500 6v6c0 4.500 3.200 7.700 7.500 9 4.300-1.300 7.500-4.500 7.500-9V6z" />
    <path d="m9.500 9.500 5 5m0-5-5 5" />
  </Icon>
)

export const WarningIcon = () => (
  <Icon name="warning">
    <path d="M10.300 4.200 2.600 17.500A2 2 0 0 0 4.300 20.500h15.400a2 2 0 0 0 1.700-3L13.700 4.200a2 2 0 0 0-3.400 0z" />
    <path d="M12 9.500v4M12 17h.01" />
  </Icon>
)

export const SpinnerIcon = () => (
  <Icon name="spinner">
    <path d="M21 12a9 9 0 1 1-6.200-8.600" />
  </Icon>
)

export const CloseIcon = () => (
  <Icon name="close">
    <path d="M18 6 6 18M6 6l12 12" />
  </Icon>
)

export const ActivityIcon = () => (
  <Icon name="activity">
    <path d="M3 12h4l3 8 4-16 3 8h4" />
  </Icon>
)

export const SignOutIcon = () => (
  <Icon name="sign-out">
    <path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4M16 17l5-5-5-5M21 12H9" />
  </Icon>
)

export const ArrowDownIcon = () => (
  <Icon name="arrow-down">
    <path d="M12 5v14M19 12l-7 7-7-7" />
  </Icon>
)
