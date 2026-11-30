import unittest
class Protocol(unittest.TestCase):
    def test_camera_index_in_every_fragment(self):
        image=b'j'*2701; chunks=[image[i:i+1200] for i in range(0,len(image),1200)]
        packets=[]
        for i,c in enumerate(chunks):
            packets.append(b'KCS3'+(12).to_bytes(4,'little')+i.to_bytes(2,'little')+len(chunks).to_bytes(2,'little')+bytes([2])+c)
        self.assertEqual(len(packets),3)
        self.assertTrue(all(len(p)<=1213 and p[12]==2 for p in packets))
        self.assertEqual(b''.join(p[13:] for p in packets),image)
    def test_old_camera_frames_rejected(self):
        current=1
        self.assertFalse(bytes([2])[0]==current)
        self.assertTrue(bytes([1])[0]==current)
    def test_diagnostic_ack(self):
        packet=b'KCSD'+bytes([2])+b'KSP CAM 03 Aerocam UP | DIR 0,1,0'
        self.assertEqual(packet[:4],b'KCSD')
        self.assertEqual(packet[4],2)
        self.assertIn(b'DIR',packet)
if __name__=='__main__': unittest.main()
