import { ParticleField } from '../common/ParticleField';
import { PointerHalo } from '../common/PointerHalo';

/**
 * AuthBackground
 * Structure : caustic-bg-wrapper > grid-flow + 4 blobs + svg-noise + scanlines + vignette + particles
 */
export function AuthBackground() {
  return (
    <div className="caustic-bg-wrapper">
      <div className="grid-flow" />
      <div className="caustic-blob blob-1" />
      <div className="caustic-blob blob-2" />
      <div className="caustic-blob blob-3" />
      <div className="caustic-blob blob-4" />
      <div className="svg-noise" />
      <div className="scanlines" />
      <div className="vignette" />
      <div className="particles-layer"><ParticleField count={78} /></div>
      <PointerHalo />
    </div>
  );
}
