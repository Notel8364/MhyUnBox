// NeteasePatcher.java — 对 netease_official jar 做最小字节码织入（ASM 9.x）
//
// 织入项：
//  [P1] FilterHelper#doSdkFilterInner
//        invokestatic Library.reviewName(String)I  →  pop; iconst_0
//        invokestatic Library.reviewWord(String)I  →  pop; iconst_0
//        理由：这两个 native 方法在脱盒环境无法加载（SDK 壳绑定官方启动器），
//              调用会抛 UnsatisfiedLinkError → 审核链路炸 → 断连。
//              0 = 审核通过（FilterHelper$ReviewCode 里 PASS 的码值）。
//
//  [P2] ClientNetworkHandler#onServerTick 方法头插入：
//        if (NetworkSocket.mRecvMsgQueue == null) { try { NetworkSocket.init(); } catch (Throwable t) {} }
//        理由：官方靠类下发保证 NetworkSocket.init() 被调用；脱盒/重连场景下
//              mRecvMsgQueue 可能为 null，onServerTick 首句 getstatic+invokevirtual 直接 NPE，
//              导致 replyHashMap 分发全断（表现为收不到 1799 房间信息 → 进不了正常对局）。
//
// 用法：
//   java -cp asm.jar;asm-tree.jar;asm-commons.jar NeteasePatcher <jar> --check
//   java -cp ... NeteasePatcher <jar> --patch [out.jar]
//
// 输出：打印每处命中的 方法名 + 指令偏移 + 替换字节数。

import org.objectweb.asm.*;
import org.objectweb.asm.tree.*;

import java.io.*;
import java.nio.file.*;
import java.util.*;
import java.util.zip.*;

public class NeteasePatcher {

    static final String FILTER_HELPER = "com/netease/mc/mod/filter/FilterHelper";
    static final String CLIENT_HANDLER = "com/netease/mc/mod/network/networkMod/ClientNetworkHandler";
    static final String NETWORK_SOCKET = "com/netease/mc/mod/network/socket/NetworkSocket";

    public static void main(String[] args) throws Exception {
        if (args.length < 2) {
            System.out.println("用法: NeteasePatcher <jar> --check|--patch [out.jar]");
            System.exit(2);
        }
        String jarPath = args[0];
        boolean patch = args[1].equals("--patch");
        String outPath = args.length > 2 ? args[2] : defaultOut(jarPath);

        Map<String, byte[]> entries = new LinkedHashMap<>();
        List<String> order = new ArrayList<>();
        try (ZipFile zf = new ZipFile(jarPath)) {
            Enumeration<? extends ZipEntry> en = zf.entries();
            while (en.hasMoreElements()) {
                ZipEntry e = en.nextElement();
                if (e.isDirectory()) continue;
                ByteArrayOutputStream bos = new ByteArrayOutputStream();
                try (InputStream is = zf.getInputStream(e)) { copy(is, bos); }
                entries.put(e.getName(), bos.toByteArray());
                order.add(e.getName());
            }
        }

        System.out.println("jar: " + jarPath + "  条目数=" + entries.size());

        int changed = 0;
        changed += patchClass(entries, FILTER_HELPER + ".class", NeteasePatcher::patchFilterHelper, patch);
        changed += patchClass(entries, CLIENT_HANDLER + ".class", NeteasePatcher::patchClientHandler, patch);

        System.out.println("\n命中并" + (patch ? "替换" : "将替换") + "的补丁点: " + changed);

        if (!patch) {
            System.out.println("（--check 模式，未写入）");
            return;
        }
        if (changed == 0) {
            System.out.println("没有任何补丁点命中 —— jar 可能已是打过补丁的版本，未写入。");
            return;
        }
        writeJar(outPath, entries, order);
        System.out.println("已写出: " + outPath);
    }

    static String defaultOut(String jarPath) {
        int i = jarPath.lastIndexOf(".jar");
        return i > 0 ? jarPath.substring(0, i) + ".patched.jar" : jarPath + ".patched.jar";
    }

    interface ClassPatch { int apply(ClassNode cn); }

    static int patchClass(Map<String, byte[]> entries, String name, ClassPatch fn, boolean write) {
        byte[] raw = entries.get(name);
        if (raw == null) {
            System.out.println("[跳过] 缺 " + name);
            return 0;
        }
        ClassReader cr = new ClassReader(raw);
        ClassNode cn = new ClassNode();
        cr.accept(cn, 0);
        int n = fn.apply(cn);
        if (n > 0 && write) {
            ClassWriter cw = new ClassWriter(ClassWriter.COMPUTE_MAXS);
            cn.accept(cw);
            byte[] nb = cw.toByteArray();
            entries.put(name, nb);
            System.out.println("  -> " + name + "  " + raw.length + "B => " + nb.length + "B");
        }
        return n;
    }

    // ---------------- [P1] FilterHelper ----------------
    static int patchFilterHelper(ClassNode cn) {
        int hits = 0;
        for (MethodNode mn : cn.methods) {
            if (!mn.name.equals("doSdkFilterInner")) continue;
            for (AbstractInsnNode insn = mn.instructions.getFirst(); insn != null; ) {
                AbstractInsnNode next = insn.getNext();
                if (insn instanceof MethodInsnNode) {
                    MethodInsnNode mi = (MethodInsnNode) insn;
                    if (mi.getOpcode() == Opcodes.INVOKESTATIC
                            && mi.owner.equals("com/netease/mc/mod/network/common/Library")
                            && (mi.name.equals("reviewName") || mi.name.equals("reviewWord"))
                            && mi.desc.equals("(Ljava/lang/String;)I")) {
                        InsnList rep = new InsnList();
                        rep.add(new InsnNode(Opcodes.POP));      // 弹掉 String 参数
                        rep.add(new InsnNode(Opcodes.ICONST_0)); // 0 = 通过
                        mn.instructions.insert(insn, rep);
                        mn.instructions.remove(insn);
                        hits++;
                        System.out.println("[P1] " + cn.name + "#" + mn.name + mn.desc
                                + "  : " + mi.name + " -> pop+iconst_0");
                    }
                }
                insn = next;
            }
        }
        return hits;
    }

    // ---------------- [P2] ClientNetworkHandler ----------------
    static int patchClientHandler(ClassNode cn) {
        for (MethodNode mn : cn.methods) {
            if (!mn.name.equals("onServerTick")) continue;

            // 幂等：已经插过就跳过
            for (AbstractInsnNode insn = mn.instructions.getFirst(); insn != null; insn = insn.getNext()) {
                if (insn instanceof MethodInsnNode) {
                    MethodInsnNode mi = (MethodInsnNode) insn;
                    if (mi.getOpcode() == Opcodes.INVOKESTATIC && mi.owner.equals(NETWORK_SOCKET)
                            && mi.name.equals("init") && mi.desc.equals("()V")) {
                        System.out.println("[P2] " + cn.name + "#" + mn.name + " 已存在 init() 调用，跳过");
                        return 0;
                    }
                }
            }

            InsnList head = new InsnList();
            LabelNode done = new LabelNode();
            LabelNode start = new LabelNode();
            LabelNode end = new LabelNode();
            LabelNode handler = new LabelNode();

            // if (NetworkSocket.mRecvMsgQueue != null) goto done;
            head.add(new FieldInsnNode(Opcodes.GETSTATIC, NETWORK_SOCKET, "mRecvMsgQueue",
                    "L" + NETWORK_SOCKET + "$MsgQueue;"));
            head.add(new JumpInsnNode(Opcodes.IFNONNULL, done));
            head.add(start);
            head.add(new MethodInsnNode(Opcodes.INVOKESTATIC, NETWORK_SOCKET, "init", "()V", false));
            head.add(end);
            head.add(new JumpInsnNode(Opcodes.GOTO, done));
            head.add(handler);
            // catch (Throwable) { }  —— 静默，避免初始化失败把 tick 打断
            head.add(new InsnNode(Opcodes.POP));
            head.add(done);

            mn.instructions.insert(head);
            mn.tryCatchBlocks.add(new TryCatchBlockNode(start, end, handler, "java/lang/Throwable"));
            System.out.println("[P2] " + cn.name + "#" + mn.name
                    + "  : 头部插入 mRecvMsgQueue 空值检查 + init() 幂等调用");
            return 1;
        }
        System.out.println("[P2] 未找到 onServerTick");
        return 0;
    }

    static void copy(InputStream is, OutputStream os) throws IOException {
        byte[] buf = new byte[65536];
        int n;
        while ((n = is.read(buf)) > 0) os.write(buf, 0, n);
    }

    static void writeJar(String out, Map<String, byte[]> entries, List<String> order) throws IOException {
        Files.deleteIfExists(Paths.get(out));
        try (ZipOutputStream zos = new ZipOutputStream(new FileOutputStream(out))) {
            for (String name : order) {
                zos.putNextEntry(new ZipEntry(name));
                zos.write(entries.get(name));
                zos.closeEntry();
            }
        }
    }
}
