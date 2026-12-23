package dk.momentumgroves.scanning;

import android.graphics.Bitmap;
import android.graphics.Rect;
import com.google.android.gms.tasks.Tasks;
import com.google.mlkit.vision.common.InputImage;
import com.google.mlkit.vision.text.Text;
import com.google.mlkit.vision.text.TextRecognition;
import com.google.mlkit.vision.text.TextRecognizer;
import com.google.mlkit.vision.text.latin.TextRecognizerOptions;

/** Reads a single upright preview frame on a worker thread. */
public final class LabelReader {
    /** Returns word boxes in preview pixels, independent of ML Kit's block order. */
    public static String recognize(Bitmap frame) throws Exception {
        TextRecognizer reader = TextRecognition.getClient(TextRecognizerOptions.DEFAULT_OPTIONS);
        try {
            Text result = Tasks.await(reader.process(InputImage.fromBitmap(frame, 0)));
            StringBuilder words = new StringBuilder();
            for (Text.TextBlock block : result.getTextBlocks()) {
                for (Text.Line line : block.getLines()) {
                    appendLine(words, line);
                }
            }
            return words.toString();
        } finally {
            reader.close();
        }
    }

    /** Separates coordinates from recognized text without retaining the source image. */
    private static void appendLine(StringBuilder words, Text.Line line) {
        for (Text.Element word : line.getElements()) {
            Rect box = word.getBoundingBox();
            if (box != null && !box.isEmpty()) {
                words.append(box.left).append('\t').append(box.right).append('\t')
                     .append(box.centerY()).append('\t').append(box.height()).append('\t')
                     .append(word.getText().replace('\n', ' ').replace('\t', ' ')).append('\n');
            }
        }
    }
}
