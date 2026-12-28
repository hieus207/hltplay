using System;using System.Diagnostics;using System.Text;using System.Runtime.InteropServices;
class P{
 [DllImport("kernel32")] static extern IntPtr OpenProcess(uint a,bool i,int p);
 [DllImport("kernel32")] static extern bool ReadProcessMemory(IntPtr h,IntPtr a,byte[] b,int n,out int r);
 static IntPtr H; static byte[] R(uint a,int n){var b=new byte[n];int r;if(!ReadProcessMemory(H,(IntPtr)(int)a,b,n,out r))throw new Exception("read "+a.ToString("x"));return b;}
 static uint U(uint a){return BitConverter.ToUInt32(R(a,4),0);}
 static void Main(string[] v){ // rows | looks <n>
  foreach(string q in v[1].Split(',')){ int pid=int.Parse(q); H=OpenProcess(0x10,false,pid); var s=new StringBuilder();
   try{ if(v[0]=="rows"){uint c=U(0x585df8);s.Append(U(c+0x10e0));for(uint i=1;i<9;i++)s.Append(" "+U(c+0x16d4+4*i));}
    else{uint l=U(U(U(0x585e88)+0x3f4)+0x40);for(uint i=1;i<=int.Parse(v[2]);i++){uint p=U(l+4*i);string n=Encoding.ASCII.GetString(R(U(p+0x44),20));n=n.Substring(0,n.IndexOf('\0'));s.Append(" "+n+":"+i+":"+(BitConverter.ToInt16(R(U(p+0x10c)+0x26,2),0)+1));}}
   }catch(Exception e){s.Append("ERR "+e.Message);} Console.WriteLine(s.ToString().Trim()); } } }
