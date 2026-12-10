import type { CategoryResult } from './api'
import { categoryInfo } from './categories'

const percent = (value: number) => `${Math.round(value * 100)}%`

export default function Results({ result }: { result: CategoryResult }) {
  const closest = categoryInfo(result.closest)

  return (
    <section className="results" aria-label="Results">
      <div className="closest">
        <span className="badge" style={{ borderColor: closest.accent }} aria-hidden="true">
          {closest.icon}
        </span>
        <div>
          <h2>{closest.label}</h2>
          <p>{percent(result.confidence)} confidence</p>
        </div>
      </div>

      {/* The API sorts these highest first. */}
      <ul className="bars">
        {result.probabilities.map(({ category, probability }) => {
          const info = categoryInfo(category)
          return (
            <li key={category}>
              <span className="bar-label">{info.label}</span>
              <span className="bar-track">
                <span
                  className="bar-fill"
                  style={{ width: percent(probability), background: info.accent }}
                />
              </span>
              <span className="bar-value">{percent(probability)}</span>
            </li>
          )
        })}
      </ul>
    </section>
  )
}
