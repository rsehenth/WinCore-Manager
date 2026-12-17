"""Separa o logo original em: placa sem engrenagem + núcleo (disco e chave) estático. Não altera o original."""
import cv2, numpy as np
src = "../../src/WinCoreManager/Assets/logo.png"
im = cv2.imread(src, -1); cx, cy, R = 254.75, 374.3, 65.0
yy, xx = np.mgrid[:512, :512]; d = np.hypot(xx+.5-cx, yy+.5-cy)
hsv = cv2.cvtColor(im[..., :3], cv2.COLOR_BGR2HSV)
light = ((hsv[..., 1] < 190) & (d < R+4)).astype(np.uint8)
mask = np.maximum(cv2.dilate(light, np.ones((7, 7), np.uint8)), (d < 40).astype(np.uint8))
plate = im.copy(); plate[..., :3] = cv2.inpaint(np.ascontiguousarray(im[..., :3]), mask*255, 9, cv2.INPAINT_TELEA)
cv2.imwrite("../../src/WinCoreManager/Assets/Visual/logo-plate.png", plate)
core = im.copy(); core[..., 3] = (np.clip(35.8 - d, 0, 1)*255).astype(np.uint8)
core[core[..., 3] == 0, :3] = 0  # RGB invisível não precisa ser distribuído.
cv2.imwrite("../../src/WinCoreManager/Assets/Visual/logo-core.png", core, [cv2.IMWRITE_PNG_COMPRESSION, 9])
g = cv2.imread("../../src/WinCoreManager/Assets/Visual/gear.png", -1); s = 2*1.02*R
M = np.float32([[s/192, 0, cx - s/2], [0, s/192, cy - s/2]])
gw = cv2.warpAffine(g, M, (512, 512), flags=cv2.INTER_AREA).astype(float)
comp = plate.astype(float); a = gw[..., 3:]/255; comp[..., :3] = gw[..., :3]*a + comp[..., :3]*(1-a)
c = core.astype(float); a = c[..., 3:]/255; comp[..., :3] = c[..., :3]*a + comp[..., :3]*(1-a)
row = np.hstack([im, plate, comp.astype(np.uint8)])
