/** Enrolment and stored faces of one person. Shown on their profile. */
export function FacePanel({ employeeId }: { employeeId: number }) {
  return <div data-employee={employeeId} />
}
